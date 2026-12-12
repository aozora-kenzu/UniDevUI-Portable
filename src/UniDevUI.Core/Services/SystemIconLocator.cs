using System.Xml.Linq;
using Microsoft.Win32;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public sealed record SystemIconReference(string FilePath, int IconIndex, bool IsImageFile);

public sealed class SystemIconCatalog
{
    private readonly Dictionary<string, RegistryAppEntry> _bySubKey;
    private readonly Dictionary<string, RegistryAppEntry> _byDisplayName;
    private readonly Dictionary<string, RegistryAppEntry> _byCleanName;
    private readonly List<(RegistryAppEntry Entry, string CleanName)> _cleanEntries;
    private readonly Dictionary<string, string> _msixByFullName;
    private readonly Dictionary<string, string> _msixByPrefix;

    public static SystemIconCatalog Empty { get; } = new(
        [],
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    public SystemIconCatalog(
        IReadOnlyList<RegistryAppEntry> regEntries,
        IReadOnlyDictionary<string, string>? msixPackageRoots = null)
    {
        var entries = regEntries ?? [];
        _bySubKey = new Dictionary<string, RegistryAppEntry>(StringComparer.OrdinalIgnoreCase);
        _byDisplayName = new Dictionary<string, RegistryAppEntry>(StringComparer.OrdinalIgnoreCase);
        _byCleanName = new Dictionary<string, RegistryAppEntry>(StringComparer.OrdinalIgnoreCase);
        _cleanEntries = new List<(RegistryAppEntry Entry, string CleanName)>(entries.Count);

        foreach (var entry in entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.SubKeyName))
            {
                TryAddOrUpgrade(_bySubKey, entry.SubKeyName.Trim(), entry);
            }
            if (!string.IsNullOrWhiteSpace(entry.DisplayName))
            {
                var disp = entry.DisplayName.Trim();
                TryAddOrUpgrade(_byDisplayName, disp, entry);

                var clean = SystemIconLocator.CleanMatchName(disp);
                if (!string.IsNullOrEmpty(clean))
                {
                    TryAddOrUpgrade(_byCleanName, clean, entry);
                    _cleanEntries.Add((entry, clean));
                }
            }
        }

        _msixByFullName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _msixByPrefix = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var roots = msixPackageRoots ?? SystemIconLocator.QueryMsixPackageRoots();
        foreach (var kv in roots)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value)) continue;
            var fullName = kv.Key.Trim();
            var rootDir = kv.Value.Trim();
            _msixByFullName.TryAdd(fullName, rootDir);

            var underscore = fullName.IndexOf('_');
            if (underscore > 0)
            {
                var prefix = fullName[..underscore].Trim();
                if (!string.IsNullOrEmpty(prefix))
                {
                    _msixByPrefix.TryAdd(prefix, rootDir);
                }
            }
        }
    }

    private static void TryAddOrUpgrade(Dictionary<string, RegistryAppEntry> map, string key, RegistryAppEntry candidate)
    {
        if (!map.TryGetValue(key, out var existing))
        {
            map[key] = candidate;
            return;
        }
        if (string.IsNullOrEmpty(existing.DisplayIcon) && !string.IsNullOrEmpty(candidate.DisplayIcon))
        {
            map[key] = candidate;
        }
        else if (string.IsNullOrEmpty(existing.InstallLocation) && !string.IsNullOrEmpty(candidate.InstallLocation))
        {
            map[key] = existing with { InstallLocation = candidate.InstallLocation };
        }
    }

    public SystemIconReference? TryLocate(string? id, string? name)
    {
        var rawId = (id ?? string.Empty).Trim();
        var rawName = (name ?? string.Empty).Trim();

        // 1. Direct MSIX package lookup: MSIX\<PackageFullName>
        if (rawId.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase))
        {
            var fullName = rawId[5..].Trim();
            if (_msixByFullName.TryGetValue(fullName, out var rootFolder))
            {
                var logo = SystemIconLocator.ResolveMsixLogoPath(rootFolder);
                if (logo is not null) return logo;
            }

            var underscore = fullName.IndexOf('_');
            if (underscore > 0)
            {
                var prefix = fullName[..underscore].Trim();
                if (_msixByPrefix.TryGetValue(prefix, out var prefixRoot))
                {
                    var logo = SystemIconLocator.ResolveMsixLogoPath(prefixRoot);
                    if (logo is not null) return logo;
                }
            }
        }

        // 2. Direct ARP registry subkey lookup: ARP\Machine\X64\<SubKeyName>
        if (rawId.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) ||
            rawId.StartsWith(@"LOCAL\", StringComparison.OrdinalIgnoreCase))
        {
            var lastSlash = rawId.LastIndexOf('\\');
            if (lastSlash >= 0 && lastSlash + 1 < rawId.Length)
            {
                var subKey = rawId[(lastSlash + 1)..].Trim();
                if (_bySubKey.TryGetValue(subKey, out var arpEntry))
                {
                    var resolved = SystemIconLocator.ResolveRegistryEntryIcon(arpEntry);
                    if (resolved is not null) return resolved;
                }
            }
        }

        // 3. Exact & cleaned DisplayName lookup in Registry Uninstall entries
        if (!string.IsNullOrEmpty(rawName))
        {
            if (_byDisplayName.TryGetValue(rawName, out var exactEntry))
            {
                var resolved = SystemIconLocator.ResolveRegistryEntryIcon(exactEntry);
                if (resolved is not null) return resolved;
            }

            var cleanName = SystemIconLocator.CleanMatchName(rawName);
            if (!string.IsNullOrEmpty(cleanName) && _byCleanName.TryGetValue(cleanName, out var cleanEntry))
            {
                var resolved = SystemIconLocator.ResolveRegistryEntryIcon(cleanEntry);
                if (resolved is not null) return resolved;
            }

            if (!string.IsNullOrEmpty(cleanName) && cleanName.Length >= 3)
            {
                foreach (var (entry, entryClean) in _cleanEntries)
                {
                    if (entryClean.Equals(cleanName, StringComparison.OrdinalIgnoreCase) ||
                        entryClean.StartsWith(cleanName + " ", StringComparison.OrdinalIgnoreCase) ||
                        cleanName.StartsWith(entryClean + " ", StringComparison.OrdinalIgnoreCase))
                    {
                        var resolved = SystemIconLocator.ResolveRegistryEntryIcon(entry);
                        if (resolved is not null) return resolved;
                    }
                }
            }
        }

        // 4. MSIX prefix fallback for Winget IDs that correspond to MSIX packages (e.g. Microsoft.WindowsTerminal)
        if (!string.IsNullOrEmpty(rawId) && !rawId.Contains('\\'))
        {
            if (_msixByPrefix.TryGetValue(rawId, out var rootFolder))
            {
                var logo = SystemIconLocator.ResolveMsixLogoPath(rootFolder);
                if (logo is not null) return logo;
            }
        }

        return null;
    }
}

public static class SystemIconLocator
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".svg",
    };

    private static readonly HashSet<string> BinaryIconExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ico", ".exe", ".dll", ".cpl", ".ocx", ".scr",
    };

    private static readonly HashSet<string> BlockedGenericBinaries = new(StringComparer.OrdinalIgnoreCase)
    {
        "msiexec.exe",
        "rundll32.exe",
        "cmd.exe",
        "conhost.exe",
        "powershell.exe",
        "pwsh.exe",
        "shell32.dll",
        "imageres.dll",
        "explorer.exe",
        "mmc.exe",
    };

    private static readonly string[] HelperExeMarkers =
    [
        "unins",
        "uninstall",
        "uninst",
        "setup",
        "update",
        "updater",
        "crash",
        "helper",
        "elevate",
        "maintenanceservice",
        "notification",
        "reporter",
        "daemon",
        "service",
        "cli",
        "console",
    ];

    public static SystemIconReference? ParseDisplayIconSpec(string? rawSpec)
    {
        var spec = (rawSpec ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(spec))
        {
            return null;
        }

        string filePath;
        var iconIndex = 0;

        if (spec.StartsWith('"'))
        {
            var closeQuote = spec.IndexOf('"', 1);
            if (closeQuote > 1)
            {
                filePath = spec[1..closeQuote].Trim();
                var remainder = spec[(closeQuote + 1)..].Trim();
                if (remainder.StartsWith(','))
                {
                    int.TryParse(remainder[1..].Trim(), out iconIndex);
                }
            }
            else
            {
                filePath = spec.Trim('"').Trim();
            }
        }
        else
        {
            var lastComma = spec.LastIndexOf(',');
            if (lastComma > 0 && int.TryParse(spec[(lastComma + 1)..].Trim(), out var parsedIdx))
            {
                filePath = spec[..lastComma].Trim().Trim('"');
                iconIndex = parsedIdx;
            }
            else
            {
                filePath = spec.Trim('"').Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        filePath = Environment.ExpandEnvironmentVariables(filePath).Trim();
        if (filePath.Length < 3)
        {
            return null;
        }

        var fileName = Path.GetFileName(filePath);
        if (string.IsNullOrEmpty(fileName) || BlockedGenericBinaries.Contains(fileName))
        {
            return null;
        }

        var ext = Path.GetExtension(filePath);
        if (ImageExtensions.Contains(ext))
        {
            return new SystemIconReference(filePath, 0, IsImageFile: true);
        }

        if (BinaryIconExtensions.Contains(ext))
        {
            return new SystemIconReference(filePath, iconIndex, IsImageFile: false);
        }

        return null;
    }

    public static bool IsUninstallerExecutablePath(string? filePath)
    {
        var fileName = Path.GetFileNameWithoutExtension(filePath ?? string.Empty).ToLowerInvariant();
        if (string.IsNullOrEmpty(fileName)) return false;
        return fileName.StartsWith("unins", StringComparison.Ordinal) ||
               fileName.Contains("uninstall", StringComparison.Ordinal);
    }

    public static SystemIconReference? ResolveRegistryEntryIcon(RegistryAppEntry entry)
    {
        var parsed = ParseDisplayIconSpec(entry.DisplayIcon);
        var hasValidDisplayIcon = parsed is not null && File.Exists(parsed.FilePath);

        // If DisplayIcon exists and is not an uninstaller stub, prefer it immediately.
        if (hasValidDisplayIcon && !IsUninstallerExecutablePath(parsed!.FilePath))
        {
            return parsed;
        }

        // Otherwise try locating the primary app executable inside InstallLocation.
        var fromInstallDir = ResolveInstallLocationExe(entry.InstallLocation, entry.DisplayName);
        if (fromInstallDir is not null)
        {
            return fromInstallDir;
        }

        // Fall back to uninstaller executable (Inno Setup often embeds the custom app icon into unins000.exe).
        return hasValidDisplayIcon ? parsed : null;
    }

    public static SystemIconReference? ResolveInstallLocationExe(string? installLocation, string? displayName)
    {
        var dir = Environment.ExpandEnvironmentVariables((installLocation ?? string.Empty).Trim().Trim('"'));
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return null;
        }

        string[] exes;
        try
        {
            exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            return null;
        }

        if (exes.Length == 0) return null;

        var cleanName = CleanMatchName(displayName ?? string.Empty);
        var nameTokens = cleanName
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 3)
            .ToArray();

        string? bestPath = null;
        var bestScore = int.MinValue;
        var eligibleCount = 0;
        string? singleEligible = null;

        foreach (var exePath in exes)
        {
            var fileName = Path.GetFileName(exePath);
            if (BlockedGenericBinaries.Contains(fileName)) continue;

            var stem = Path.GetFileNameWithoutExtension(exePath).ToLowerInvariant();
            if (string.IsNullOrEmpty(stem)) continue;

            var isHelper = HelperExeMarkers.Any(m => stem.Contains(m, StringComparison.Ordinal));
            if (isHelper) continue;

            eligibleCount++;
            singleEligible = exePath;

            var score = 0;
            var compactClean = cleanName.Replace(" ", string.Empty, StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(compactClean) && stem.Equals(compactClean, StringComparison.OrdinalIgnoreCase))
            {
                score = 100;
            }
            else if (nameTokens.Any(t => stem.Equals(t, StringComparison.OrdinalIgnoreCase)))
            {
                score = 80;
            }
            else if (nameTokens.Any(t => stem.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                score = 50;
            }
            else if (!string.IsNullOrEmpty(compactClean) && compactClean.Contains(stem, StringComparison.OrdinalIgnoreCase) && stem.Length >= 4)
            {
                score = 40;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestPath = exePath;
            }
        }

        if (bestScore >= 40 && bestPath is not null)
        {
            return new SystemIconReference(bestPath, 0, IsImageFile: false);
        }

        if (eligibleCount == 1 && singleEligible is not null)
        {
            return new SystemIconReference(singleEligible, 0, IsImageFile: false);
        }

        return null;
    }

    public static SystemIconReference? ResolveMsixLogoPath(string? packageRootFolder)
    {
        var root = (packageRootFolder ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        var manifestPath = Path.Combine(root, "AppxManifest.xml");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        try
        {
            var doc = XDocument.Load(manifestPath);
            var candidateRelPaths = new List<string>(4);

            // 1. Prefer Square44x44Logo (standard app list / taskbar icon), then Square150x150Logo
            foreach (var elem in doc.Descendants())
            {
                if (!elem.Name.LocalName.Equals("VisualElements", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var sq44 = elem.Attribute("Square44x44Logo")?.Value?.Trim();
                if (!string.IsNullOrEmpty(sq44)) candidateRelPaths.Add(sq44);

                var sq150 = elem.Attribute("Square150x150Logo")?.Value?.Trim();
                if (!string.IsNullOrEmpty(sq150)) candidateRelPaths.Add(sq150);

                var sq30 = elem.Attribute("Square30x30Logo")?.Value?.Trim();
                if (!string.IsNullOrEmpty(sq30)) candidateRelPaths.Add(sq30);
            }

            // 2. Fallback to <Properties><Logo>
            var propsLogo = doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName.Equals("Logo", StringComparison.OrdinalIgnoreCase) &&
                                     e.Parent?.Name.LocalName.Equals("Properties", StringComparison.OrdinalIgnoreCase) == true)
                ?.Value?.Trim();
            if (!string.IsNullOrEmpty(propsLogo))
            {
                candidateRelPaths.Add(propsLogo);
            }

            foreach (var relPath in candidateRelPaths)
            {
                var resolved = ResolveQualifiedAssetPath(root, relPath);
                if (resolved is not null)
                {
                    return resolved;
                }
            }
        }
        catch
        {
            // Unreadable or restricted AppxManifest.xml.
        }

        return null;
    }

    public static SystemIconReference? ResolveQualifiedAssetPath(string packageRootFolder, string relativeLogoPath)
    {
        var normalizedRel = relativeLogoPath.Replace('/', '\\').TrimStart('\\');
        if (string.IsNullOrWhiteSpace(normalizedRel))
        {
            return null;
        }

        var fullCandidate = Path.Combine(packageRootFolder, normalizedRel);
        var assetDir = Path.GetDirectoryName(fullCandidate);
        var stem = Path.GetFileNameWithoutExtension(fullCandidate);
        var ext = Path.GetExtension(fullCandidate);

        if (string.IsNullOrWhiteSpace(assetDir) || string.IsNullOrWhiteSpace(stem) || string.IsNullOrWhiteSpace(ext))
        {
            return null;
        }

        var candidates = new List<string>();
        if (File.Exists(fullCandidate))
        {
            candidates.Add(fullCandidate);
        }

        if (Directory.Exists(assetDir))
        {
            try
            {
                foreach (var f in Directory.GetFiles(assetDir, $"{stem}.*{ext}", SearchOption.TopDirectoryOnly))
                {
                    if (!candidates.Contains(f, StringComparer.OrdinalIgnoreCase))
                    {
                        candidates.Add(f);
                    }
                }
            }
            catch
            {
                // Ignore directory enumeration failure.
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        string? best = null;
        var bestScore = int.MinValue;

        foreach (var path in candidates)
        {
            var fileName = Path.GetFileName(path).ToLowerInvariant();
            var score = ScoreMsixAssetFileName(fileName, stem.ToLowerInvariant(), ext.ToLowerInvariant());
            if (score > bestScore)
            {
                bestScore = score;
                best = path;
            }
        }

        if (best is null)
        {
            return null;
        }

        var isImage = ImageExtensions.Contains(Path.GetExtension(best));
        return new SystemIconReference(best, 0, isImage);
    }

    private static int ScoreMsixAssetFileName(string fileNameLower, string stemLower, string extLower)
    {
        var score = 0;

        // Avoid high-contrast accessibility and light-theme-only dark silhouettes on our dark theme.
        if (fileNameLower.Contains("contrast-black", StringComparison.Ordinal) ||
            fileNameLower.Contains("contrast-white", StringComparison.Ordinal))
        {
            score -= 500;
        }
        if (fileNameLower.Contains("altform-lightunplated", StringComparison.Ordinal) ||
            fileNameLower.Contains("theme-light", StringComparison.Ordinal))
        {
            score -= 200;
        }

        // Prefer unplated (transparent background) & dark-theme variants.
        if (fileNameLower.Contains("altform-unplated", StringComparison.Ordinal))
        {
            score += 180;
        }
        else if (fileNameLower.Contains("altform-colorful", StringComparison.Ordinal))
        {
            score += 140;
        }
        if (fileNameLower.Contains("theme-dark", StringComparison.Ordinal))
        {
            score += 60;
        }

        // Prefer crisp 48px / 64px / 200% scale assets.
        if (fileNameLower.Contains("targetsize-48", StringComparison.Ordinal)) score += 120;
        else if (fileNameLower.Contains("targetsize-64", StringComparison.Ordinal)) score += 115;
        else if (fileNameLower.Contains("targetsize-32", StringComparison.Ordinal)) score += 95;
        else if (fileNameLower.Contains("targetsize-256", StringComparison.Ordinal)) score += 90;
        else if (fileNameLower.Contains("targetsize-24", StringComparison.Ordinal)) score += 75;
        else if (fileNameLower.Contains("targetsize-16", StringComparison.Ordinal)) score += 40;

        if (fileNameLower.Contains("scale-200", StringComparison.Ordinal)) score += 100;
        else if (fileNameLower.Contains("scale-150", StringComparison.Ordinal)) score += 90;
        else if (fileNameLower.Contains("scale-125", StringComparison.Ordinal)) score += 80;
        else if (fileNameLower.Contains("scale-100", StringComparison.Ordinal)) score += 70;
        else if (fileNameLower.Contains("scale-400", StringComparison.Ordinal)) score += 60;

        if (fileNameLower == stemLower + extLower)
        {
            score += 50;
        }

        return score;
    }

    public static Dictionary<string, string> QueryMsixPackageRoots()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!OperatingSystem.IsWindows())
        {
            return map;
        }

        try
        {
            using var pkgKey = Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages",
                writable: false);
            if (pkgKey is not null)
            {
                foreach (var fullName in pkgKey.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = pkgKey.OpenSubKey(fullName, writable: false);
                        var root = (sub?.GetValue("PackageRootFolder") as string)?.Trim();
                        if (!string.IsNullOrEmpty(root))
                        {
                            map.TryAdd(fullName, root);
                        }
                    }
                    catch
                    {
                        // Skip inaccessible subkey.
                    }
                }
            }
        }
        catch
        {
            // Ignore registry access error.
        }

        return map;
    }

    internal static string CleanMatchName(string raw)
    {
        var s = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(s)) return string.Empty;

        var paren = s.IndexOf('(');
        if (paren > 1)
        {
            s = s[..paren].Trim();
        }

        var tokens = s.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        while (tokens.Count > 1 && IsTrailingVersionOrTag(tokens[^1]))
        {
            tokens.RemoveAt(tokens.Count - 1);
        }

        return string.Join(' ', tokens).Trim();
    }

    private static bool IsTrailingVersionOrTag(string token)
    {
        var t = token.Trim();
        if (string.IsNullOrEmpty(t)) return true;

        var lower = t.ToLowerInvariant();
        if (lower is "version" or "x64" or "x86" or "arm64" or "64-bit" or "32-bit" or "en-us")
        {
            return true;
        }

        var hasDigit = false;
        foreach (var ch in t)
        {
            if (char.IsDigit(ch))
            {
                hasDigit = true;
            }
            else if (ch is not ('.' or '-' or 'v' or 'V' or '+'))
            {
                return false;
            }
        }
        return hasDigit;
    }
}
