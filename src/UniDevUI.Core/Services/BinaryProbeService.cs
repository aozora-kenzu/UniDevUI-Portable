using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace UniDevUI.Core.Services;

public static partial class BinaryProbeService
{
    private static readonly ConcurrentDictionary<string, string> VersionCache = new(StringComparer.Ordinal);

    [GeneratedRegex(@"\b(?:go|v)?(\d+\.\d+(?:\.\d+)?)\b")]
    private static partial Regex SemverRegex();

    [GeneratedRegex(@"7-Zip(?:\s*\([^)]+\))?\s+(\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex SevenZipVerRegex();

    public static async Task<string> ProbeBinaryVersionAsync(string appId, string? exePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return string.Empty;
        }
        if (exePath.Contains(@"\microsoft\windowsapps\", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        FileInfo info;
        try
        {
            info = new FileInfo(exePath);
            if (!info.Exists)
            {
                return string.Empty;
            }
        }
        catch
        {
            return string.Empty;
        }

        var lowerExe = exePath.ToLowerInvariant();
        var cacheKey = $"{appId.ToLowerInvariant()}|{lowerExe}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        if (lowerExe.EndsWith(".bat", StringComparison.Ordinal) || lowerExe.EndsWith(".cmd", StringComparison.Ordinal))
        {
            var (_, phpPath) = PathManagerService.ResolveEffectiveBinary("php.exe");
            cacheKey += "|" + phpPath.ToLowerInvariant();
        }

        if (VersionCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var args = VersionArgsForApp(appId, Path.GetFileName(exePath));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));

        try
        {
            var output = await RunQuickVersionCommandAsync(exePath, args, timeoutCts.Token).ConfigureAwait(false);
            var ver = ExtractVersionString(appId, output);
            if (!string.IsNullOrEmpty(ver))
            {
                VersionCache[cacheKey] = ver;
            }
            return ver;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string ExtractVersionString(string appId, string? output)
    {
        var trimmed = (output ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        var normalized = trimmed.Replace("\r\n", "\n");
        var nlIdx = normalized.IndexOf('\n');
        var firstLine = nlIdx >= 0 ? normalized[..nlIdx] : normalized;

        if (string.Equals(appId, "7zip", StringComparison.OrdinalIgnoreCase))
        {
            var m7 = SevenZipVerRegex().Match(firstLine);
            if (m7.Success)
            {
                return m7.Groups[1].Value;
            }
        }

        var m = SemverRegex().Match(firstLine);
        return m.Success ? m.Groups[1].Value : string.Empty;
    }

    private static string[] VersionArgsForApp(string appId, string baseName)
    {
        var id = appId.ToLowerInvariant();
        var bn = baseName.ToLowerInvariant();
        if (id == "go" || bn == "go.exe") return ["version"];
        if (id == "php" || bn == "php.exe") return ["-v"];
        if (id == "gcc" || bn == "gcc.exe") return ["-dumpfullversion", "-dumpversion"];
        if (id == "7zip" || bn is "7zr.exe" or "7z.exe" or "7za.exe") return [];
        return ["--version"];
    }

    private static async Task<string> RunQuickVersionCommandAsync(string exePath, string[] args, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        var effectivePath = PathManagerService.EffectiveProcessPath();
        if (!string.IsNullOrEmpty(effectivePath))
        {
            startInfo.Environment["PATH"] = effectivePath;
        }

        var isBatch = exePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                      exePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

        if (isBatch)
        {
            startInfo.FileName = "cmd.exe";
            var argPart = args.Length > 0 ? " " + string.Join(" ", args) : string.Empty;
            startInfo.Arguments = $"/d /c \"\"{exePath}\"{argPart}\"";
        }
        else
        {
            startInfo.FileName = exePath;
            foreach (var a in args)
            {
                startInfo.ArgumentList.Add(a);
            }
        }

        using var proc = new Process { StartInfo = startInfo };
        if (!proc.Start())
        {
            return string.Empty;
        }

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);

        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore kill errors.
            }
            return string.Empty;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
    }
}
