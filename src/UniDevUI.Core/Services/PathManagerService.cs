using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static class PathManagerService
{
    public const string UserEnvSubkey = @"Environment";
    public const string SystemEnvSubkey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
    public const int WarnPathLength = 2047;
    public const int MaxPathLength = 32767;

    private static readonly object PathWriteLock = new();

    private const nint HwndBroadcast = 0xffff;
    private const uint WmSettingChange = 0x001a;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint BroadcastTimeoutMs = 5000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern nint SendMessageTimeoutW(
        nint hWnd,
        uint msg,
        nuint wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out nuint lpdwResult);

    public static (List<string> Entries, RegistryValueKind ValueKind) GetUserPathEntries()
    {
        var (raw, kind) = ReadRawUserPath();
        return (SplitPathList(raw), kind);
    }

    private static (string Raw, RegistryValueKind ValueKind) ReadRawUserPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UserEnvSubkey, writable: false);
        if (key is null)
        {
            return (string.Empty, RegistryValueKind.ExpandString);
        }

        var raw = key.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;
        var kind = RegistryValueKind.ExpandString;
        try
        {
            kind = key.GetValueKind("Path");
        }
        catch
        {
            // Default to ExpandString if value kind query fails.
        }

        return (raw, kind);
    }

    public static List<string> SetAppPath(string baseDir, string appId, string newBinDir)
    {
        var cleanNew = NormalizePath(newBinDir);
        if (string.IsNullOrEmpty(cleanNew))
        {
            throw new ArgumentException("Target PATH directory is empty.", nameof(newBinDir));
        }

        var (raw, origKind) = ReadRawUserPath();
        var updated = ComputeUpdatedAppPath(SplitPathList(raw), baseDir, appId, cleanNew);
        WriteUserPath(updated, origKind, raw);
        BroadcastEnvironmentChange();
        return updated;
    }

    public static bool RemoveAppPath(string baseDir, string appId)
    {
        var (raw, origKind) = ReadRawUserPath();
        var (updated, removed) = ComputeRemovedAppPath(SplitPathList(raw), baseDir, appId);
        if (!removed)
        {
            return false;
        }
        WriteUserPath(updated, origKind, raw);
        BroadcastEnvironmentChange();
        return true;
    }

    public static bool AddDirToUserPath(string dir)
    {
        var clean = NormalizePath(dir);
        if (string.IsNullOrEmpty(clean))
        {
            throw new ArgumentException("Directory is empty.", nameof(dir));
        }

        var (raw, origKind) = ReadRawUserPath();
        var entries = SplitPathList(raw);
        if (ContainsDir(entries, clean))
        {
            return false;
        }

        entries.Add(clean);
        WriteUserPath(entries, origKind, raw);
        BroadcastEnvironmentChange();
        return true;
    }

    public static List<UserPathEntry> InspectUserPathEntries(string baseDir)
    {
        var (entries, _) = GetUserPathEntries();
        var baseNorm = NormalizePath(baseDir);
        var basePrefix = baseNorm.ToLowerInvariant() + @"\";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new List<UserPathEntry>(entries.Count);

        for (var idx = 0; idx < entries.Count; idx++)
        {
            var raw = entries[idx];
            var expanded = ExpandPathEntry(raw);
            var normKey = !string.IsNullOrEmpty(expanded) ? expanded : NormalizePath(raw);
            var duplicate = !string.IsNullOrEmpty(normKey) && !seen.Add(normKey);
            var managed = !string.IsNullOrEmpty(baseNorm) &&
                          (string.Equals(expanded, baseNorm, StringComparison.OrdinalIgnoreCase) ||
                           expanded.StartsWith(basePrefix, StringComparison.OrdinalIgnoreCase));

            output.Add(new UserPathEntry(
                Index: idx,
                Path: raw,
                Expanded: expanded,
                Exists: DirectoryExists(expanded),
                Managed: managed,
                Duplicate: duplicate));
        }

        return output;
    }

    public static List<string> MoveUserPathEntry(int index, int delta)
    {
        var (raw, origKind) = ReadRawUserPath();
        var entries = SplitPathList(raw);
        var (updated, moved) = SwapPathEntries(entries, index, delta);
        if (!moved)
        {
            return entries;
        }
        WriteUserPath(updated, origKind, raw);
        BroadcastEnvironmentChange();
        return updated;
    }

    public static List<string> RemoveUserPathEntry(int index, string expectedPath)
    {
        var (raw, origKind) = ReadRawUserPath();
        var entries = SplitPathList(raw);
        var (updated, removed) = RemovePathEntryFromList(entries, index, expectedPath);
        if (!removed)
        {
            throw new InvalidOperationException($"User PATH entry not found: {expectedPath}");
        }
        WriteUserPath(updated, origKind, raw);
        BroadcastEnvironmentChange();
        return updated;
    }

    public static (List<string> Removed, List<string> Kept) CleanUserPathEntries()
    {
        var (raw, origKind) = ReadRawUserPath();
        var entries = SplitPathList(raw);
        var (kept, removed) = FilterCleanPathEntries(entries, existsFn: null, ExpandPathEntry);
        if (removed.Count == 0)
        {
            return ([], entries);
        }
        WriteUserPath(kept, origKind, raw);
        BroadcastEnvironmentChange();
        return (removed, kept);
    }

    public static Dictionary<string, string> ActiveVersions(string baseDir)
    {
        var (entries, _) = GetUserPathEntries();
        var baseNorm = NormalizePath(baseDir);
        var basePrefix = baseNorm.ToLowerInvariant() + @"\";
        var active = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var norm = NormalizePath(entry);
            if (!norm.StartsWith(basePrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var rel = norm[basePrefix.Length..];
            var parts = rel.Split('\\');
            if (parts.Length >= 2 && !string.IsNullOrEmpty(parts[0]) && !string.IsNullOrEmpty(parts[1]))
            {
                active.TryAdd(parts[0], parts[1]);
            }
        }
        return active;
    }

    public static (string Scope, string FullPath) ResolveEffectiveBinary(string? binaryName)
    {
        if (string.IsNullOrWhiteSpace(binaryName))
        {
            return (string.Empty, string.Empty);
        }

        var sysPath = ReadExpandedPath(Registry.LocalMachine, SystemEnvSubkey);
        if (!string.IsNullOrEmpty(sysPath))
        {
            foreach (var dir in SplitPathList(sysPath))
            {
                var candidate = FindExecutableInDir(dir, binaryName);
                if (!string.IsNullOrEmpty(candidate))
                {
                    return ("System PATH", candidate);
                }
            }
        }

        var usrPath = ReadExpandedPath(Registry.CurrentUser, UserEnvSubkey);
        if (!string.IsNullOrEmpty(usrPath))
        {
            foreach (var dir in SplitPathList(usrPath))
            {
                var candidate = FindExecutableInDir(dir, binaryName);
                if (!string.IsNullOrEmpty(candidate))
                {
                    return ("User PATH", candidate);
                }
            }
        }

        return (string.Empty, string.Empty);
    }

    public static ConflictInfo? DetectBinaryConflict(string? binaryName, string? expectedDir)
    {
        if (string.IsNullOrWhiteSpace(binaryName))
        {
            return null;
        }

        var expectedNorm = NormalizePath(expectedDir);

        var sysPath = ReadExpandedPath(Registry.LocalMachine, SystemEnvSubkey);
        if (!string.IsNullOrEmpty(sysPath))
        {
            foreach (var dir in SplitPathList(sysPath))
            {
                var candidate = FindExecutableInDir(dir, binaryName);
                if (!string.IsNullOrEmpty(candidate) &&
                    !string.Equals(NormalizePath(dir), expectedNorm, StringComparison.OrdinalIgnoreCase))
                {
                    return new ConflictInfo("System PATH (HKLM)", candidate);
                }
            }
        }

        var usrPath = ReadExpandedPath(Registry.CurrentUser, UserEnvSubkey);
        if (!string.IsNullOrEmpty(usrPath))
        {
            foreach (var dir in SplitPathList(usrPath))
            {
                var normDir = NormalizePath(dir);
                if (string.Equals(normDir, expectedNorm, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                var candidate = FindExecutableInDir(dir, binaryName);
                if (!string.IsNullOrEmpty(candidate))
                {
                    return new ConflictInfo("User PATH (HKCU)", candidate);
                }
            }
        }

        return null;
    }

    public static string EffectiveProcessPath()
    {
        var parts = new List<string>();
        var sysPath = ReadExpandedPath(Registry.LocalMachine, SystemEnvSubkey);
        if (!string.IsNullOrEmpty(sysPath))
        {
            parts.AddRange(SplitPathList(sysPath));
        }
        var usrPath = ReadExpandedPath(Registry.CurrentUser, UserEnvSubkey);
        if (!string.IsNullOrEmpty(usrPath))
        {
            parts.AddRange(SplitPathList(usrPath));
        }
        return string.Join(";", parts);
    }

    public static void BroadcastEnvironmentChange()
    {
        try
        {
            _ = SendMessageTimeoutW(
                HwndBroadcast,
                WmSettingChange,
                0,
                "Environment",
                SmtoAbortIfHung,
                BroadcastTimeoutMs,
                out _);
        }
        catch
        {
            // Best-effort Windows Explorer notification.
        }
    }

    // --- Pure Testable Helpers ---

    public static List<string> ComputeUpdatedAppPath(
        IReadOnlyList<string> entries,
        string baseDir,
        string appId,
        string newBinDir)
    {
        var cleanNew = NormalizePath(newBinDir);
        var appRoot = NormalizePath(Path.Combine(baseDir, appId));
        var updated = new List<string>(entries.Count + 1);
        var replaced = false;

        foreach (var entry in entries)
        {
            var norm = NormalizePath(entry);
            if (string.IsNullOrEmpty(norm))
            {
                continue;
            }
            if (IsManagedAppEntry(norm, appRoot) || string.Equals(norm, cleanNew, StringComparison.OrdinalIgnoreCase))
            {
                if (!replaced)
                {
                    updated.Add(cleanNew);
                    replaced = true;
                }
                continue;
            }
            updated.Add(entry);
        }

        if (!replaced)
        {
            updated.Insert(0, cleanNew);
        }

        return updated;
    }

    public static (List<string> Updated, bool Removed) ComputeRemovedAppPath(
        IReadOnlyList<string> entries,
        string baseDir,
        string appId)
    {
        var appRoot = NormalizePath(Path.Combine(baseDir, appId));
        var updated = new List<string>(entries.Count);
        var removed = false;

        foreach (var entry in entries)
        {
            var norm = NormalizePath(entry);
            if (string.IsNullOrEmpty(norm))
            {
                continue;
            }
            if (IsManagedAppEntry(norm, appRoot))
            {
                removed = true;
                continue;
            }
            updated.Add(entry);
        }

        return (updated, removed);
    }

    public static (List<string> Updated, bool Moved) SwapPathEntries(IReadOnlyList<string> entries, int index, int delta)
    {
        if (delta == 0)
        {
            return ([.. entries], false);
        }
        if (index < 0 || index >= entries.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"Invalid PATH index {index}");
        }

        var step = delta < 0 ? -1 : 1;
        var target = index + step;
        if (target < 0 || target >= entries.Count)
        {
            return ([.. entries], false);
        }

        var output = new List<string>(entries);
        (output[index], output[target]) = (output[target], output[index]);
        return (output, true);
    }

    public static (List<string> Updated, bool Removed) RemovePathEntryFromList(
        IReadOnlyList<string> entries,
        int index,
        string expectedPath)
    {
        var targetIdx = -1;
        var expNorm = NormalizePath(expectedPath);
        if (index >= 0 && index < entries.Count)
        {
            if (string.IsNullOrEmpty(expNorm) ||
                string.Equals(NormalizePath(entries[index]), expNorm, StringComparison.OrdinalIgnoreCase))
            {
                targetIdx = index;
            }
        }

        if (targetIdx < 0 && !string.IsNullOrEmpty(expNorm))
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (string.Equals(NormalizePath(entries[i]), expNorm, StringComparison.OrdinalIgnoreCase))
                {
                    targetIdx = i;
                    break;
                }
            }
        }

        if (targetIdx < 0)
        {
            return ([.. entries], false);
        }

        var output = new List<string>(entries.Count - 1);
        for (var i = 0; i < entries.Count; i++)
        {
            if (i != targetIdx)
            {
                output.Add(entries[i]);
            }
        }
        return (output, true);
    }

    public static (List<string> Kept, List<string> Removed) FilterCleanPathEntries(
        IReadOnlyList<string> entries,
        Func<string, bool>? existsFn,
        Func<string, string>? expandFn = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<string>(entries.Count);
        var removed = new List<string>();

        foreach (var entry in entries)
        {
            var expanded = expandFn is not null ? expandFn(entry) : NormalizePath(entry);
            var norm = NormalizePath(expanded);
            if (string.IsNullOrEmpty(norm))
            {
                norm = NormalizePath(entry);
            }

            if (IsMalformedPathEntry(entry) || string.IsNullOrEmpty(norm) || !seen.Add(norm) || (existsFn is not null && !existsFn(entry)))
            {
                removed.Add(entry);
                continue;
            }
            kept.Add(entry);
        }

        return (kept, removed);
    }

    public static bool IsMalformedPathEntry(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return true;
        }
        foreach (var ch in trimmed)
        {
            if (ch < 0x20 || ch is '<' or '>' or '|' or '*' or '?')
            {
                return true;
            }
        }
        return false;
    }

    public static bool ContainsDir(IEnumerable<string> entries, string dir)
    {
        var target = NormalizePath(dir);
        if (string.IsNullOrEmpty(target))
        {
            return false;
        }
        foreach (var entry in entries)
        {
            if (string.Equals(NormalizePath(entry), target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static string ExpandPathEntry(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }
        return NormalizePath(Environment.ExpandEnvironmentVariables(trimmed));
    }

    public static List<string> SplitPathList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }
        var output = new List<string>();
        foreach (var seg in raw.Split(';'))
        {
            var trimmed = seg.Trim().Trim('"');
            if (!string.IsNullOrEmpty(trimmed))
            {
                output.Add(trimmed);
            }
        }
        return output;
    }

    public static string NormalizePath(string? p)
    {
        var trimmed = (p ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }
        try
        {
            var cleaned = Path.GetFullPath(trimmed);
            if (cleaned.Length > 3)
            {
                cleaned = cleaned.TrimEnd('\\', '/');
            }
            return cleaned;
        }
        catch
        {
            var fallback = trimmed.Replace('/', '\\');
            if (fallback.Length > 3)
            {
                fallback = fallback.TrimEnd('\\');
            }
            return fallback;
        }
    }

    public static bool IsManagedAppEntry(string normEntry, string normAppRoot)
    {
        var entryLower = normEntry.ToLowerInvariant();
        var rootLower = normAppRoot.ToLowerInvariant();
        return entryLower == rootLower || entryLower.StartsWith(rootLower + @"\", StringComparison.Ordinal);
    }

    public static int CompareSemver(string? a, string? b)
    {
        static int[] ParseParts(string? s)
        {
            var clean = (s ?? string.Empty).Trim().ToLowerInvariant();
            if (clean.StartsWith('v'))
            {
                clean = clean[1..];
            }
            if (string.IsNullOrEmpty(clean))
            {
                return [];
            }
            var dashIdx = clean.IndexOfAny(['-', '+']);
            if (dashIdx >= 0)
            {
                clean = clean[..dashIdx];
            }
            var rawParts = clean.Split('.');
            var nums = new int[rawParts.Length];
            for (var i = 0; i < rawParts.Length; i++)
            {
                nums[i] = int.TryParse(rawParts[i], out var n) ? n : 0;
            }
            return nums;
        }

        var pa = ParseParts(a);
        var pb = ParseParts(b);
        var maxLen = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < maxLen; i++)
        {
            var va = i < pa.Length ? pa[i] : 0;
            var vb = i < pb.Length ? pb[i] : 0;
            if (va < vb) return -1;
            if (va > vb) return 1;
        }
        return 0;
    }

    public static string VersionBranchPrefix(string? appId, string? ver)
    {
        var clean = (ver ?? string.Empty).Trim().ToLowerInvariant();
        if (clean.StartsWith("go", StringComparison.Ordinal))
        {
            clean = clean[2..];
        }
        if (clean.StartsWith('v'))
        {
            clean = clean[1..];
        }
        if (string.IsNullOrEmpty(clean))
        {
            return string.Empty;
        }
        var dashIdx = clean.IndexOfAny(['-', '+']);
        if (dashIdx >= 0)
        {
            clean = clean[..dashIdx];
        }
        var parts = clean.Split('.');
        if (parts.Length == 0 || string.IsNullOrEmpty(parts[0]))
        {
            return string.Empty;
        }

        return (appId ?? string.Empty).ToLowerInvariant() switch
        {
            "php" or "go" or "composer" or "python" when parts.Length >= 2 && !string.IsNullOrEmpty(parts[1])
                => $"{parts[0]}.{parts[1]}",
            _ => parts[0],
        };
    }

    public static string DefaultPathBackupFile()
    {
        var dir = Path.GetDirectoryName(SettingsService.SettingsPath())
                  ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UniDevUI");
        return Path.Combine(dir, "path_backup.json");
    }

    public static bool HasPreviousPathBackup(string? backupFile = null) =>
        File.Exists(string.IsNullOrWhiteSpace(backupFile) ? DefaultPathBackupFile() : backupFile);

    public static bool ValidatePathLength(string joined)
    {
        if (joined.Length > MaxPathLength)
        {
            throw new InvalidOperationException(
                $"HKCU User PATH length ({joined.Length} chars) exceeds Windows registry limit ({MaxPathLength}).");
        }
        return joined.Length > WarnPathLength;
    }

    public static void SavePathBackup(string rawPath, RegistryValueKind kind, string? backupFile = null)
    {
        var path = string.IsNullOrWhiteSpace(backupFile) ? DefaultPathBackupFile() : backupFile;
        var payload = JsonSerializer.Serialize(new PathBackupRecord(rawPath, kind.ToString(), DateTimeOffset.UtcNow));
        AtomicFileService.WriteAllTextAtomic(path, payload);
    }

    public static PathBackupRecord? LoadPathBackup(string? backupFile = null)
    {
        var path = string.IsNullOrWhiteSpace(backupFile) ? DefaultPathBackupFile() : backupFile;
        if (!File.Exists(path))
        {
            return null;
        }
        var raw = File.ReadAllText(path);
        return JsonSerializer.Deserialize<PathBackupRecord>(raw);
    }

    public static int RestorePreviousUserPath(string? backupFile = null)
    {
        var backup = LoadPathBackup(backupFile)
            ?? throw new InvalidOperationException("No previous User PATH backup is available.");

        var kind = Enum.TryParse<RegistryValueKind>(backup.ValueKind, ignoreCase: true, out var parsed)
            ? parsed
            : RegistryValueKind.ExpandString;

        var entries = SplitPathList(backup.RawPath);
        WriteUserPath(entries, kind, expectedRawBeforeWrite: null, backupFile: backupFile);
        BroadcastEnvironmentChange();
        return entries.Count;
    }

    public sealed record PathBackupRecord(string RawPath, string ValueKind, DateTimeOffset SavedAtUtc);

    private static void WriteUserPath(
        IReadOnlyList<string> entries,
        RegistryValueKind origKind,
        string? expectedRawBeforeWrite = null,
        string? backupFile = null)
    {
        var joined = string.Join(";", entries);
        ValidatePathLength(joined);

        lock (PathWriteLock)
        {
            using var key = Registry.CurrentUser.CreateSubKey(UserEnvSubkey, writable: true)
                ?? throw new InvalidOperationException(@"Failed opening HKCU\Environment for writing.");

            var currentRaw = key.GetValue("Path", string.Empty, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;
            if (expectedRawBeforeWrite is not null &&
                !string.Equals(currentRaw, expectedRawBeforeWrite, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("User PATH was modified by another process. Please refresh and retry.");
            }

            RegistryValueKind currentKind = origKind;
            try
            {
                currentKind = key.GetValueKind("Path");
            }
            catch
            {
                // Keep caller kind if Path value does not yet exist.
            }

            SavePathBackup(currentRaw, currentKind, backupFile);

            var targetKind = origKind == RegistryValueKind.String && !joined.Contains('%', StringComparison.Ordinal)
                ? RegistryValueKind.String
                : RegistryValueKind.ExpandString;

            key.SetValue("Path", joined, targetKind);
        }
    }

    private static string ReadExpandedPath(RegistryKey root, string subkey)
    {
        try
        {
            using var key = root.OpenSubKey(subkey, writable: false);
            return key?.GetValue("Path", string.Empty, RegistryValueOptions.None) as string ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string FindExecutableInDir(string dir, string binaryName)
    {
        var clean = dir.Trim();
        if (string.IsNullOrEmpty(clean))
        {
            return string.Empty;
        }
        var candidate = Path.Combine(clean, binaryName);
        return File.Exists(candidate) ? candidate : string.Empty;
    }

    private static bool DirectoryExists(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir);
}
