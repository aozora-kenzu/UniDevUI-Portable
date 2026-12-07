using System.Globalization;
using System.Text;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static class IgnoredConfigService
{
    public static string ConfigPath(string appDir) => Path.Combine(appDir, "data", "ignored_updates.conf");

    public static string EnsureConfig(string appDir)
    {
        var confPath = ConfigPath(appDir);
        Directory.CreateDirectory(Path.GetDirectoryName(confPath)!);

        if (!File.Exists(confPath))
        {
            var legacyPath = Path.Combine(appDir, "ignored_updates.conf");
            if (File.Exists(legacyPath))
            {
                File.Move(legacyPath, confPath);
            }
            else
            {
                File.WriteAllText(confPath, DefaultIgnoredConf(), new UTF8Encoding(false));
            }
        }
        return confPath;
    }

    public static string DefaultIgnoredConf() => """
        # ==============================================================================
        # UniDevUI - Ignored Apps & Pinned Versions (Windows Apps / Updates)
        # ==============================================================================
        # File ini tersimpan di folder tempat UniDevUI.exe berada.
        # Aplikasi di daftar ini disembunyikan dari daftar Update & Installed utama,
        # serta ikut di-pin di Winget Windows jika berasal dari source winget/msstore.
        # Edit dengan Notepad lalu klik Reload, atau kelola langsung lewat UI UniDevUI.
        # ==============================================================================
        """.Replace("\r\n", "\n").Replace("\n", "\r\n");

    public static (List<IgnoredApp> Items, Dictionary<string, IgnoredApp> ById) ParseFile(string confPath)
    {
        var byId = new Dictionary<string, IgnoredApp>(StringComparer.OrdinalIgnoreCase);
        var list = new List<IgnoredApp>();
        if (!File.Exists(confPath))
        {
            return (list, byId);
        }

        IgnoredApp? current = null;

        void Flush()
        {
            if (current is null || string.IsNullOrWhiteSpace(current.Id))
            {
                current = null;
                return;
            }
            if (string.IsNullOrWhiteSpace(current.Name))
            {
                current.Name = current.Id;
            }
            var key = current.Id.ToLowerInvariant();
            if (!byId.ContainsKey(key))
            {
                byId[key] = current;
                list.Add(current);
            }
            current = null;
        }

        foreach (var rawLine in File.ReadLines(confPath))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith(';'))
            {
                continue;
            }
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                Flush();
                var id = line[1..^1].Trim();
                if (!string.IsNullOrEmpty(id))
                {
                    current = new IgnoredApp { Id = id };
                }
                continue;
            }
            if (current is null)
            {
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }
            var k = line[..eq].Trim().ToLowerInvariant();
            var v = line[(eq + 1)..].Trim();
            switch (k)
            {
                case "name":
                    current.Name = v;
                    break;
                case "source":
                    current.Source = v.ToLowerInvariant();
                    break;
                case "winget_pinned":
                    current.WingetPinned = string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)
                                        || v == "1"
                                        || string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase);
                    break;
                case "skipped_version":
                    current.SkippedVersion = v;
                    break;
                case "pause_until":
                    current.PauseUntil = v;
                    break;
                case "reason":
                    current.Reason = v;
                    break;
            }
        }

        Flush();
        return (list, byId);
    }

    public static void AddIgnoredApp(string confPath, IgnoredApp entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Id))
        {
            throw new ArgumentException("Package ID cannot be empty.", nameof(entry));
        }

        var (list, byId) = ParseFile(confPath);
        entry.Id = entry.Id.Trim();
        if (string.IsNullOrWhiteSpace(entry.Name))
        {
            entry.Name = entry.Id;
        }

        var key = entry.Id.ToLowerInvariant();
        if (byId.TryGetValue(key, out var existing))
        {
            if (existing.WingetPinned == entry.WingetPinned &&
                existing.Name == entry.Name &&
                existing.SkippedVersion == entry.SkippedVersion &&
                existing.PauseUntil == entry.PauseUntil &&
                existing.Reason == entry.Reason)
            {
                return;
            }

            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, entry.Id, StringComparison.OrdinalIgnoreCase))
                {
                    list[i] = entry;
                    break;
                }
            }
        }
        else
        {
            list.Add(entry);
        }

        WriteIgnoredFile(confPath, list);
    }

    public static (IgnoredApp? Removed, bool Found) RemoveIgnoredApp(string confPath, string id)
    {
        var (list, _) = ParseFile(confPath);
        IgnoredApp? removed = null;
        var filtered = new List<IgnoredApp>(list.Count);
        var target = id.Trim();

        foreach (var item in list)
        {
            if (removed is null && string.Equals(item.Id, target, StringComparison.OrdinalIgnoreCase))
            {
                removed = item;
                continue;
            }
            filtered.Add(item);
        }

        if (removed is null)
        {
            return (null, false);
        }

        WriteIgnoredFile(confPath, filtered);
        return (removed, true);
    }

    public static bool IsPausedActive(IgnoredApp? entry, DateTimeOffset now)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.PauseUntil))
        {
            return false;
        }
        if (!DateTime.TryParseExact(entry.PauseUntil.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var untilDate))
        {
            return false;
        }
        var endOfDay = new DateTimeOffset(untilDate.Year, untilDate.Month, untilDate.Day, 23, 59, 59, now.Offset);
        return now <= endOfDay;
    }

    public static (bool FullIgnored, bool VersionSkipped) EvaluatePolicy(
        IgnoredApp? entry,
        bool hasEntry,
        string? availableVersion,
        DateTimeOffset? now = null)
    {
        if (!hasEntry || entry is null)
        {
            return (false, false);
        }

        var skipVer = (entry.SkippedVersion ?? string.Empty).Trim().ToLowerInvariant().TrimStart('v');
        var pauseRaw = (entry.PauseUntil ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(skipVer) && string.IsNullOrEmpty(pauseRaw))
        {
            return (true, false);
        }

        if (IsPausedActive(entry, now ?? DateTimeOffset.Now))
        {
            return (false, true);
        }

        var curAvail = (availableVersion ?? string.Empty).Trim().ToLowerInvariant().TrimStart('v');
        if (!string.IsNullOrEmpty(skipVer) && !string.IsNullOrEmpty(curAvail) && curAvail == skipVer)
        {
            return (false, true);
        }

        return (false, false);
    }

    private static void WriteIgnoredFile(string confPath, List<IgnoredApp> list)
    {
        var sb = new StringBuilder();
        sb.Append(DefaultIgnoredConf().TrimEnd('\r', '\n'));
        foreach (var item in list)
        {
            sb.Append("\r\n\r\n");
            sb.Append($"[{item.Id}]\r\n");
            sb.Append($"name = {item.Name}\r\n");
            if (!string.IsNullOrEmpty(item.Source))
            {
                sb.Append($"source = {item.Source}\r\n");
            }
            sb.Append(item.WingetPinned ? "winget_pinned = true\r\n" : "winget_pinned = false\r\n");
            if (!string.IsNullOrEmpty(item.SkippedVersion))
            {
                sb.Append($"skipped_version = {item.SkippedVersion}\r\n");
            }
            if (!string.IsNullOrEmpty(item.PauseUntil))
            {
                sb.Append($"pause_until = {item.PauseUntil}\r\n");
            }
            if (!string.IsNullOrEmpty(item.Reason))
            {
                sb.Append($"reason = {item.Reason}\r\n");
            }
        }
        sb.Append("\r\n");
        File.WriteAllText(confPath, sb.ToString(), new UTF8Encoding(false));
    }
}
