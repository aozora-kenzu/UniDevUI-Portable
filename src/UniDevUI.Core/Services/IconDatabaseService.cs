using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public sealed class IconDatabaseService
{
    public const string IconDatabaseUrl =
        "https://github.com/Devolutions/UniGetUI/raw/refs/heads/main/WebBasedData/screenshot-database-v2.json";
    public const string DefaultTheSvgIconsDir = @"D:\thesvg\public\icons";

    private static readonly Dictionary<string, string[]> TheSvgKnownMappings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["node"] = ["nodejs"],
        ["nodejs"] = ["nodejs"],
        ["openjs.nodejs"] = ["nodejs"],
        ["openjs.nodejs.lts"] = ["nodejs"],
        ["php"] = ["php"],
        ["composer"] = ["composer"],
        ["composer.composer"] = ["composer"],
        ["go"] = ["go"],
        ["golang.go"] = ["go"],
        ["git"] = ["git"],
        ["git.git"] = ["git"],
        ["pocketbase"] = ["pocketbase"],
        ["sqlite"] = ["sqlite"],
        ["sqlite.sqlite"] = ["sqlite"],
        ["python"] = ["python"],
        ["python.python.3.13"] = ["python"],
        ["python.python.3.12"] = ["python"],
        ["dotnet"] = ["dotnet"],
        ["microsoft.dotnet.sdk.10"] = ["dotnet"],
        ["microsoft.dotnet.sdk.9"] = ["dotnet"],
        ["microsoft.dotnet.sdk.8"] = ["dotnet"],
        ["rust"] = ["rust"],
        ["rustlang.rustup"] = ["rust"],
        ["cargo"] = ["rust"],
        ["gcc"] = ["gcc", "mingw-w64"],
        ["mingw"] = ["mingw-w64", "gcc"],
        ["mingw-w64"] = ["mingw-w64", "gcc"],
        ["cmake"] = ["cmake"],
        ["kitware.cmake"] = ["cmake"],
        ["7zip"] = ["7zip"],
        ["7zip.7zip"] = ["7zip"],
        ["webview2"] = ["microsoft-edge"],
        ["vsbuildtools"] = ["visual-studio"],
        ["wails"] = ["wails"],
        ["wails2"] = ["wails"],
        ["wails3"] = ["wails"],
        ["tauri"] = ["tauri"],
        ["scoop"] = ["scoop"],
        ["choco"] = ["chocolatey"],
        ["chocolatey"] = ["chocolatey"],
        ["npm"] = ["npm"],
        ["pnpm"] = ["pnpm"],
        ["bun"] = ["bun"],
        ["oven-sh.bun"] = ["bun"],
        ["uv"] = ["uv"],
        ["astral-sh.uv"] = ["uv"],
        ["pip"] = ["pypi", "python"],
        ["pypi"] = ["pypi"],
        ["psgallery"] = ["powershell"],
        ["microsoft.powershell"] = ["powershell"],
        ["mozilla.firefox"] = ["firefox"],
        ["firefox"] = ["firefox"],
        ["google.chrome"] = ["google-chrome", "chrome"],
        ["chrome"] = ["google-chrome", "chrome"],
        ["brave.brave"] = ["brave"],
        ["brave"] = ["brave"],
        ["microsoft.edge"] = ["microsoft-edge"],
        ["edge"] = ["microsoft-edge"],
        ["microsoft.visualstudiocode"] = ["visual-studio-code"],
        ["vscode"] = ["visual-studio-code"],
        ["zedindustries.zed"] = ["zed"],
        ["zed"] = ["zed"],
        ["google.antigravity"] = ["google-antigravity", "antigravity-google"],
        ["antigravity"] = ["google-antigravity", "antigravity-google"],
        ["notepad++.notepad++"] = ["notepadplusplus"],
        ["notepadplusplus"] = ["notepadplusplus"],
        ["notepad++"] = ["notepadplusplus"],
        ["discord.discord"] = ["discord"],
        ["discord"] = ["discord"],
        ["telegram.telegramdesktop"] = ["telegram"],
        ["telegram"] = ["telegram"],
        ["whatsapp.whatsapp"] = ["whatsapp"],
        ["whatsapp"] = ["whatsapp"],
        ["videolan.vlc"] = ["vlc-media-player"],
        ["vlc"] = ["vlc-media-player"],
        ["vlc media player"] = ["vlc-media-player"],
        ["spotify.spotify"] = ["spotify"],
        ["spotify"] = ["spotify"],
        ["obsidian.obsidian"] = ["obsidian"],
        ["obsidian"] = ["obsidian"],
        ["thedocumentfoundation.libreoffice"] = ["libreoffice"],
        ["libreoffice"] = ["libreoffice"],
        ["bitwarden.bitwarden"] = ["bitwarden"],
        ["bitwarden"] = ["bitwarden"],
        ["mozilla.thunderbird"] = ["thunderbird"],
        ["thunderbird"] = ["thunderbird"],
        ["notion.notion"] = ["notion"],
        ["notion"] = ["notion"],
        ["zoom.zoom"] = ["zoom"],
        ["zoom"] = ["zoom"],
        ["slacktechnologies.slack"] = ["slack"],
        ["slack"] = ["slack"],
        ["google.googledrive"] = ["google-drive"],
        ["google-drive"] = ["google-drive"],
        ["qbittorrent.qbittorrent"] = ["qbittorrent"],
        ["qbittorrent"] = ["qbittorrent"],
        ["docker.dockerdesktop"] = ["docker"],
        ["docker"] = ["docker"],
        ["github.cli"] = ["github"],
        ["gh"] = ["github"],
        ["postman.postman"] = ["postman"],
        ["postman"] = ["postman"],
    };

    public static readonly TimeSpan IconDatabaseTtl = TimeSpan.FromHours(24);
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly object _syncLock = new();
    private Dictionary<string, IconMedia> _exact = new(StringComparer.Ordinal);
    private Dictionary<string, IconMedia> _lower = new(StringComparer.OrdinalIgnoreCase);
    private bool _loaded;
    private DateTime _lastAttemptUtc;

    public static IconDatabaseService Default { get; } = new();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("UniDevUI/2.0 (Icon Database Sync)");
        return client;
    }

    public static string DefaultCachePath()
    {
        var dir = Path.GetDirectoryName(SettingsService.SettingsPath())
                  ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UniDevUI");
        return Path.Combine(dir, "icon_database_v2.json");
    }

    public int EntryCount
    {
        get
        {
            lock (_syncLock)
            {
                return _lower.Count;
            }
        }
    }

    public void LoadFromFile(string cachePath)
    {
        var bytes = File.ReadAllBytes(cachePath);
        LoadFromBytes(bytes);
    }

    public void LoadFromBytes(ReadOnlySpan<byte> data)
    {
        using var doc = JsonDocument.Parse(data.ToArray());
        if (!doc.RootElement.TryGetProperty("icons_and_screenshots", out var root) ||
            root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Missing icons_and_screenshots in icon database JSON.");
        }

        var exact = new Dictionary<string, IconMedia>(StringComparer.Ordinal);
        var lower = new Dictionary<string, IconMedia>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in root.EnumerateObject())
        {
            var key = prop.Name.Trim();
            if (string.IsNullOrEmpty(key) || prop.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var icon = prop.Value.TryGetProperty("icon", out var iconProp)
                ? SanitizeHttpUrl(iconProp.GetString())
                : string.Empty;

            var shots = new List<string>();
            if (prop.Value.TryGetProperty("images", out var imgsProp) && imgsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var img in imgsProp.EnumerateArray())
                {
                    var clean = SanitizeHttpUrl(img.GetString());
                    if (!string.IsNullOrEmpty(clean))
                    {
                        shots.Add(clean);
                    }
                }
            }

            if (string.IsNullOrEmpty(icon) && shots.Count == 0)
            {
                continue;
            }

            var entry = new IconMedia(icon, shots);
            exact[key] = entry;
            if (!lower.TryGetValue(key, out var prev) || (string.IsNullOrEmpty(prev.Icon) && !string.IsNullOrEmpty(entry.Icon)))
            {
                lower[key] = entry;
            }
        }

        lock (_syncLock)
        {
            _exact = exact;
            _lower = lower;
            _loaded = true;
        }
    }

    public async Task<bool> EnsureSyncedAsync(
        string cachePath,
        string? endpointUrl = null,
        TimeSpan? ttl = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cachePath))
        {
            throw new ArgumentException("Empty icon cache path.", nameof(cachePath));
        }

        var targetUrl = string.IsNullOrWhiteSpace(endpointUrl) ? IconDatabaseUrl : endpointUrl.Trim();
        var effectiveTtl = ttl is { TotalSeconds: > 0 } ? ttl.Value : IconDatabaseTtl;

        try
        {
            var info = new FileInfo(cachePath);
            if (info.Exists && info.Length > 1024)
            {
                if (EntryCount == 0)
                {
                    try { LoadFromFile(cachePath); } catch { }
                }
                if (DateTime.UtcNow - info.LastWriteTimeUtc < effectiveTtl && EntryCount > 0)
                {
                    return false;
                }
            }
        }
        catch
        {
            // Ignore cache stat errors.
        }

        lock (_syncLock)
        {
            if (_lastAttemptUtc != DateTime.MinValue && DateTime.UtcNow - _lastAttemptUtc < TimeSpan.FromMinutes(2))
            {
                return false;
            }
            _lastAttemptUtc = DateTime.UtcNow;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

        using var resp = await Http.GetAsync(targetUrl, timeoutCts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} from {targetUrl}");
        }

        var body = await resp.Content.ReadAsByteArrayAsync(timeoutCts.Token).ConfigureAwait(false);
        if (body.Length > 16 * 1024 * 1024)
        {
            throw new InvalidOperationException("Icon database exceeds 16 MB limit.");
        }

        LoadFromBytes(body);

        try
        {
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var tmp = cachePath + ".tmp";
            await File.WriteAllBytesAsync(tmp, body, ct).ConfigureAwait(false);
            File.Move(tmp, cachePath, overwrite: true);
        }
        catch
        {
            // Cache write failure is non-fatal.
        }

        return true;
    }

    public IconMedia Lookup(string? manager, string? id, string? name)
    {
        Dictionary<string, IconMedia> exact;
        Dictionary<string, IconMedia> lower;
        bool loaded;

        lock (_syncLock)
        {
            loaded = _loaded;
            exact = _exact;
            lower = _lower;
        }

        if (!loaded || lower.Count == 0)
        {
            return new IconMedia(string.Empty, []);
        }

        foreach (var key in GenerateIconLookupKeys(manager, id, name))
        {
            if (exact.TryGetValue(key, out var m))
            {
                return new IconMedia(m.Icon, [.. m.Screenshots]);
            }
            if (lower.TryGetValue(key, out var ml))
            {
                return new IconMedia(ml.Icon, [.. ml.Screenshots]);
            }
        }

        return new IconMedia(string.Empty, []);
    }

    public static List<string> GenerateIconLookupKeys(string? manager, string? id, string? name)
    {
        var rawId = (id ?? string.Empty).Trim();
        var rawName = (name ?? string.Empty).Trim();
        var mgrNorm = PackageManagerHubService.NormalizeManager(manager);

        var mgrTitle = mgrNorm switch
        {
            PackageManagerHubService.ManagerScoop => "Scoop",
            PackageManagerHubService.ManagerChoco => "Chocolatey",
            PackageManagerHubService.ManagerNpm => "Npm",
            PackageManagerHubService.ManagerPnpm => "Pnpm",
            PackageManagerHubService.ManagerBun => "Bun",
            PackageManagerHubService.ManagerUv or PackageManagerHubService.ManagerPip => "Pip",
            PackageManagerHubService.ManagerCargo => "Cargo",
            PackageManagerHubService.ManagerDotnet => ".NET Tool",
            PackageManagerHubService.ManagerPSGallery => "PowerShell7",
            _ => "Winget",
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new List<string>();
        void Add(string? k)
        {
            var trimmed = (k ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
            {
                keys.Add(trimmed);
            }
        }

        if (!string.IsNullOrEmpty(rawId))
        {
            Add($"{mgrTitle}.{rawId}");
            Add(rawId);
        }

        switch (mgrNorm)
        {
            case PackageManagerHubService.ManagerWinget:
                if (rawId.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) ||
                    rawId.StartsWith(@"LOCAL\", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = rawId.Split('\\');
                    Add(parts[^1]);
                }
                else if (rawId.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase))
                {
                    var after = rawId[5..];
                    var idx = after.IndexOf('_');
                    if (idx > 0)
                    {
                        var pkgPart = after[..idx];
                        Add(pkgPart);
                        var dot = pkgPart.IndexOf('.');
                        if (dot >= 0 && dot + 1 < pkgPart.Length)
                        {
                            Add(pkgPart[(dot + 1)..]);
                        }
                    }
                }
                else
                {
                    var dot = rawId.IndexOf('.');
                    if (dot >= 0 && dot + 1 < rawId.Length)
                    {
                        var noPub = rawId[(dot + 1)..];
                        Add(noPub);
                        Add(SlugifyIconCandidate(noPub));
                        var dot2 = noPub.IndexOf('.');
                        if (dot2 > 0)
                        {
                            Add(noPub[..dot2]);
                        }
                    }
                }
                break;

            case PackageManagerHubService.ManagerScoop:
                var slash = rawId.LastIndexOf('/');
                var scoopBase = slash >= 0 && slash + 1 < rawId.Length ? rawId[(slash + 1)..] : rawId;
                Add(TrimSuffixFold(scoopBase, ".app"));
                break;

            case PackageManagerHubService.ManagerChoco:
                var chocoBase = TrimSuffixFold(rawId, ".install");
                chocoBase = TrimSuffixFold(chocoBase, ".portable");
                chocoBase = TrimSuffixFold(chocoBase, ".commandline");
                Add(chocoBase);
                break;
        }

        if (!string.IsNullOrEmpty(rawId))
        {
            Add(SlugifyIconCandidate(rawId));
        }

        if (!string.IsNullOrEmpty(rawName))
        {
            Add(rawName);
            Add(SlugifyIconCandidate(rawName));
            var paren = rawName.IndexOf('(');
            if (paren > 1)
            {
                var cleanName = rawName[..paren].Trim();
                Add(cleanName);
                Add(SlugifyIconCandidate(cleanName));
            }
        }

        return keys;
    }

    internal static string SlugifyIconCandidate(string raw)
    {
        var cleaned = raw.Trim();
        cleaned = TrimSuffixFold(cleaned, ".install");
        cleaned = TrimSuffixFold(cleaned, ".portable");
        cleaned = cleaned.ToLowerInvariant();

        var sb = new StringBuilder(cleaned.Length);
        var prevDash = false;
        foreach (var ch in cleaned)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if (sb.Length > 0 && !prevDash)
            {
                sb.Append('-');
                prevDash = true;
            }
        }
        return sb.ToString().Trim('-');
    }

    internal static string TrimSuffixFold(string s, string suffix) =>
        s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? s[..^suffix.Length] : s;

    public static List<string> ResolveTheSvgSlugCandidates(string? manager, string? id, string? name)
    {
        var rawId = (id ?? string.Empty).Trim();
        var rawName = (name ?? string.Empty).Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var slugs = new List<string>();

        void AddSlug(string? candidate)
        {
            var s = (candidate ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s))
            {
                return;
            }
            if (s.EndsWith("-browser", StringComparison.OrdinalIgnoreCase))
            {
                s = s[..^"-browser".Length].Trim('-');
            }
            if (string.IsNullOrEmpty(s) || s.Contains("-browser", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (seen.Add(s))
            {
                slugs.Add(s);
            }
        }

        void AddMappedOrSlug(string? input)
        {
            var t = (input ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(t))
            {
                return;
            }
            if (TheSvgKnownMappings.TryGetValue(t, out var mapped))
            {
                foreach (var m in mapped)
                {
                    AddSlug(m);
                }
            }
            AddSlug(SlugifyIconCandidate(t));
        }

        AddMappedOrSlug(rawId);

        if (!string.IsNullOrEmpty(rawId))
        {
            var dot = rawId.IndexOf('.');
            if (dot > 0 && dot + 1 < rawId.Length)
            {
                var tail = rawId[(dot + 1)..];
                AddMappedOrSlug(tail);
            }
            var slash = rawId.LastIndexOf('/');
            if (slash > 0 && slash + 1 < rawId.Length)
            {
                var tail = rawId[(slash + 1)..];
                AddMappedOrSlug(tail);
            }
        }

        if (!string.IsNullOrEmpty(rawName))
        {
            var plusNormalized = rawName.Replace("++", "plusplus", StringComparison.Ordinal);
            AddMappedOrSlug(plusNormalized);

            var paren = plusNormalized.IndexOf('(');
            if (paren > 1)
            {
                AddMappedOrSlug(plusNormalized[..paren].Trim());
            }

            if (rawName.EndsWith(" Browser", StringComparison.OrdinalIgnoreCase))
            {
                AddMappedOrSlug(rawName[..^" Browser".Length].Trim());
            }
        }

        if (slugs.Count == 0 && !string.IsNullOrWhiteSpace(manager))
        {
            AddMappedOrSlug(manager);
        }

        return slugs;
    }

    public static string FindTheSvgIconPath(string? iconsRootDir, string? manager, string? id, string? name)
    {
        if (string.IsNullOrWhiteSpace(iconsRootDir) || !Directory.Exists(iconsRootDir))
        {
            return string.Empty;
        }

        foreach (var slug in ResolveTheSvgSlugCandidates(manager, id, name))
        {
            if (slug.Contains("-browser", StringComparison.OrdinalIgnoreCase) ||
                slug.IndexOfAny(['\\', '/', ':']) >= 0)
            {
                continue;
            }

            var folder = Path.Combine(iconsRootDir, slug);
            if (!Directory.Exists(folder))
            {
                continue;
            }

            var darkSvg = Path.Combine(folder, "dark.svg");
            if (File.Exists(darkSvg))
            {
                return darkSvg;
            }

            var defaultSvg = Path.Combine(folder, "default.svg");
            if (File.Exists(defaultSvg))
            {
                return defaultSvg;
            }
        }

        return string.Empty;
    }

    public static string BuildMonogram(string? name, string? id)
    {
        var source = !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : (id ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(source))
        {
            return "?";
        }

        var parts = source.Split([' ', '-', '_', '.', '/', '\\', '@'], StringSplitOptions.RemoveEmptyEntries);
        var initials = new List<char>(2);
        foreach (var part in parts)
        {
            foreach (var ch in part)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    initials.Add(char.ToUpperInvariant(ch));
                    break;
                }
            }
            if (initials.Count >= 2)
            {
                return new string(initials.ToArray());
            }
        }

        var flat = new List<char>(2);
        foreach (var ch in source)
        {
            if (char.IsLetterOrDigit(ch))
            {
                flat.Add(char.ToUpperInvariant(ch));
                if (flat.Count >= 2)
                {
                    break;
                }
            }
        }

        return flat.Count > 0 ? new string(flat.ToArray()) : "?";
    }

    public static string ComputeCacheFileName(string? url)
    {
        var clean = SanitizeHttpUrl(url);
        if (string.IsNullOrEmpty(clean))
        {
            return string.Empty;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(clean));
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant() + ".img";
    }

    private static readonly Regex SvgPaintAttrRegex = new(
        @"\b(?<attr>fill|stroke)\s*=\s*(?<q>[""'])(?<val>[^""']+)(?:\k<q>)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SvgPaintStyleRegex = new(
        @"(?<prefix>\b(?:fill|stroke)\s*:\s*)(?<val>[^;""']+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SvgAlphaMaskBlockRegex = new(
        @"<mask\b[^>]*mask-type\s*[:=][^>]*alpha[^>]*>[\s\S]*?</mask>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Ensures monochrome black / dark-only / currentColor SVGs remain clearly legible on the Zed dark theme
    /// while leaving colorful multi-tone icons completely untouched, and normalizes Figma alpha masks for Skia.
    /// </summary>
    public static string NormalizeSvgForDarkTheme(string? svgXml)
    {
        if (string.IsNullOrWhiteSpace(svgXml))
        {
            return svgXml ?? string.Empty;
        }

        var updated = Regex.Replace(svgXml, "currentColor", "#E6EAF0", RegexOptions.IgnoreCase);

        var paintValues = new List<string>();
        foreach (Match m in SvgPaintAttrRegex.Matches(updated))
        {
            paintValues.Add(m.Groups["val"].Value.Trim());
        }
        foreach (Match m in SvgPaintStyleRegex.Matches(updated))
        {
            paintValues.Add(m.Groups["val"].Value.Trim());
        }

        var concrete = paintValues
            .Where(v => !string.IsNullOrEmpty(v) &&
                        !v.Equals("none", StringComparison.OrdinalIgnoreCase) &&
                        !v.Equals("transparent", StringComparison.OrdinalIgnoreCase) &&
                        !v.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (concrete.Count == 0)
        {
            // Implicit black SVG (no explicit fill declared) -> default fill on root <svg>
            updated = Regex.Replace(
                updated,
                @"<svg(?=\s|>)",
                "<svg fill=\"#E6EAF0\"",
                RegexOptions.IgnoreCase,
                TimeSpan.FromSeconds(1));
            return NormalizeAlphaMasksForSkia(updated);
        }

        var hasLightOrColorful = concrete.Any(v => !IsDarkOnlyPaint(v));
        if (hasLightOrColorful)
        {
            return NormalizeAlphaMasksForSkia(updated);
        }

        updated = SvgPaintAttrRegex.Replace(updated, m =>
        {
            var val = m.Groups["val"].Value.Trim();
            return IsDarkOnlyPaint(val)
                ? $"{m.Groups["attr"].Value}={m.Groups["q"].Value}#E6EAF0{m.Groups["q"].Value}"
                : m.Value;
        });

        updated = SvgPaintStyleRegex.Replace(updated, m =>
        {
            var val = m.Groups["val"].Value.Trim();
            return IsDarkOnlyPaint(val)
                ? $"{m.Groups["prefix"].Value}#E6EAF0"
                : m.Value;
        });

        return NormalizeAlphaMasksForSkia(updated);
    }

    // Svg.Skia evaluates <mask> using luminance rather than CSS mask-type:alpha,
    // so alpha masks exported from Figma with fill="black" become #FFFFFF to remain opaque.
    private static string NormalizeAlphaMasksForSkia(string svgXml) =>
        SvgAlphaMaskBlockRegex.Replace(svgXml, maskMatch =>
        {
            var block = SvgPaintAttrRegex.Replace(maskMatch.Value, attrMatch =>
            {
                if (!attrMatch.Groups["attr"].Value.Equals("fill", StringComparison.OrdinalIgnoreCase))
                {
                    return attrMatch.Value;
                }
                var val = attrMatch.Groups["val"].Value.Trim();
                if (string.IsNullOrEmpty(val) ||
                    val.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                    val.Equals("transparent", StringComparison.OrdinalIgnoreCase) ||
                    val.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
                {
                    return attrMatch.Value;
                }
                var q = attrMatch.Groups["q"].Value;
                return $"{attrMatch.Groups["attr"].Value}={q}#FFFFFF{q}";
            });

            return SvgPaintStyleRegex.Replace(block, styleMatch =>
            {
                if (!styleMatch.Groups["prefix"].Value.StartsWith("fill", StringComparison.OrdinalIgnoreCase))
                {
                    return styleMatch.Value;
                }
                var val = styleMatch.Groups["val"].Value.Trim();
                if (string.IsNullOrEmpty(val) ||
                    val.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                    val.Equals("transparent", StringComparison.OrdinalIgnoreCase) ||
                    val.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
                {
                    return styleMatch.Value;
                }
                return $"{styleMatch.Groups["prefix"].Value}#FFFFFF";
            });
        });

    private static bool IsDarkOnlyPaint(string paint)
    {
        var p = paint.Trim().ToLowerInvariant();
        if (p is "black" or "#000" or "#000000")
        {
            return true;
        }
        if (p.StartsWith('#') && p.Length == 4 &&
            int.TryParse($"{p[1]}{p[1]}", System.Globalization.NumberStyles.HexNumber, null, out var r3) &&
            int.TryParse($"{p[2]}{p[2]}", System.Globalization.NumberStyles.HexNumber, null, out var g3) &&
            int.TryParse($"{p[3]}{p[3]}", System.Globalization.NumberStyles.HexNumber, null, out var b3))
        {
            return ((0.2126 * r3) + (0.7152 * g3) + (0.0722 * b3)) / 255.0 < 0.22;
        }
        if (p.StartsWith('#') && (p.Length == 7 || p.Length == 9) &&
            int.TryParse(p.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, null, out var r6) &&
            int.TryParse(p.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out var g6) &&
            int.TryParse(p.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, null, out var b6))
        {
            return ((0.2126 * r6) + (0.7152 * g6) + (0.0722 * b6)) / 255.0 < 0.22;
        }
        return false;
    }

    internal static string SanitizeHttpUrl(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            trimmed = "https:" + trimmed;
        }
        return trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : string.Empty;
    }
}
