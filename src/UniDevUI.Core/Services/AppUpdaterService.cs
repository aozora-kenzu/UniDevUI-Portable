using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public sealed record AppUpdateInfo(
    string CurrentVersion,
    string LatestVersion,
    bool UpdateAvailable,
    string ReleaseUrl,
    string AssetUrl,
    string AssetName,
    long AssetSize,
    string ReleaseNotes,
    string CheckedAtText,
    string StatusMessage);

public static class AppUpdaterService
{
    public const string RepoSlug = "aozora-kenzu/UniDevUI-Portable";
    public const string RepoUrl = "https://github.com/aozora-kenzu/UniDevUI-Portable";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/aozora-kenzu/UniDevUI-Portable/releases/latest";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("UniDevUI/2.0 (Portable Self-Updater)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static async Task<AppUpdateInfo> CheckLatestReleaseAsync(
        string currentVersion,
        CancellationToken ct = default)
    {
        var nowStr = DateTime.Now.ToString("HH:mm:ss");
        using var resp = await Http.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotFound)
        {
            return new AppUpdateInfo(
                currentVersion,
                currentVersion,
                false,
                RepoUrl,
                string.Empty,
                string.Empty,
                0,
                string.Empty,
                nowStr,
                "No published release found yet");
        }

        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"GitHub Releases API returned HTTP {(int)resp.StatusCode}");
        }

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseReleaseJson(json, currentVersion, nowStr);
    }

    public static AppUpdateInfo ParseReleaseJson(string json, string currentVersion, string? checkedAt = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tp) ? (tp.GetString() ?? string.Empty).Trim() : string.Empty;
        var latestVer = tag.TrimStart('v', 'V');
        var htmlUrl = root.TryGetProperty("html_url", out var hp) ? (hp.GetString() ?? RepoUrl).Trim() : RepoUrl;
        var notes = root.TryGetProperty("body", out var bp) ? (bp.GetString() ?? string.Empty).Trim() : string.Empty;

        var (assetUrl, assetName, assetSize) = SelectBestPortableAsset(root);
        var updateAvail = !string.IsNullOrEmpty(latestVer) && CompareAppVersions(currentVersion, latestVer) < 0;

        return new AppUpdateInfo(
            currentVersion,
            string.IsNullOrEmpty(latestVer) ? currentVersion : latestVer,
            updateAvail,
            htmlUrl,
            assetUrl,
            assetName,
            assetSize,
            notes,
            checkedAt ?? DateTime.Now.ToString("HH:mm:ss"),
            string.Empty);
    }

    public static int CompareAppVersions(string currentVer, string latestVer)
    {
        var curCore = StripPrerelease(currentVer);
        var latCore = StripPrerelease(latestVer);
        var cmp = PathManagerService.CompareSemver(curCore, latCore);
        if (cmp != 0)
        {
            return cmp;
        }
        var curPre = currentVer.Contains('-');
        var latPre = latestVer.Contains('-');
        if (curPre != latPre)
        {
            return curPre ? -1 : 1;
        }
        return 0;
    }

    private static string StripPrerelease(string v)
    {
        var t = (v ?? string.Empty).Trim().TrimStart('v', 'V');
        var dash = t.IndexOf('-');
        return dash >= 0 ? t[..dash] : t;
    }

    private static (string Url, string Name, long Size) SelectBestPortableAsset(JsonElement releaseRoot)
    {
        if (!releaseRoot.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return (string.Empty, string.Empty, 0);
        }

        string bestExeUrl = string.Empty, bestExeName = string.Empty;
        long bestExeSize = 0;
        string bestZipUrl = string.Empty, bestZipName = string.Empty;
        long bestZipSize = 0;

        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var np) ? (np.GetString() ?? string.Empty).Trim() : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var up) ? (up.GetString() ?? string.Empty).Trim() : string.Empty;
            var size = asset.TryGetProperty("size", out var sp) && sp.TryGetInt64(out var sVal) ? sVal : 0;

            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
            {
                continue;
            }

            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(bestExeUrl) || name.Contains("UniDevUI", StringComparison.OrdinalIgnoreCase))
                {
                    bestExeUrl = url;
                    bestExeName = name;
                    bestExeSize = size;
                }
            }
            else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                     (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase) ||
                      name.Contains("portable", StringComparison.OrdinalIgnoreCase) ||
                      string.IsNullOrEmpty(bestZipUrl)))
            {
                bestZipUrl = url;
                bestZipName = name;
                bestZipSize = size;
            }
        }

        return !string.IsNullOrEmpty(bestExeUrl)
            ? (bestExeUrl, bestExeName, bestExeSize)
            : (bestZipUrl, bestZipName, bestZipSize);
    }

    public static async Task DownloadAndSchedulePortableRestartAsync(
        AppUpdateInfo info,
        string currentExePath,
        Action<ProgressEvent>? onProgress,
        BiLogger? log,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.AssetUrl))
        {
            throw new InvalidOperationException("No downloadable portable Windows asset (.exe or .zip) found on this release.");
        }
        if (string.IsNullOrWhiteSpace(currentExePath) || !File.Exists(currentExePath))
        {
            throw new FileNotFoundException("Current UniDevUI executable path could not be resolved.", currentExePath);
        }

        var exeDir = Path.GetDirectoryName(currentExePath)!;
        var tempWorkDir = Path.Combine(Path.GetTempPath(), $"UniDevUI_Update_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempWorkDir);

        log?.Invoke("INFO",
            $"Downloading UniDevUI v{info.LatestVersion} ({info.AssetName})...",
            $"Mengunduh UniDevUI v{info.LatestVersion} ({info.AssetName})...");

        var downloadedPath = await ArchiveService.DownloadFileNamedAsync(
            info.AssetUrl,
            tempWorkDir,
            info.AssetName,
            onProgress,
            log,
            ct).ConfigureAwait(false);

        var stagedExePath = currentExePath + ".new";
        if (downloadedPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(downloadedPath);
            var exeEntry = archive.Entries.FirstOrDefault(e => e.Name.Equals("UniDevUI.exe", StringComparison.OrdinalIgnoreCase))
                ?? archive.Entries.FirstOrDefault(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (exeEntry is null)
            {
                throw new InvalidDataException("Downloaded update ZIP does not contain an .exe binary.");
            }
            exeEntry.ExtractToFile(stagedExePath, overwrite: true);
        }
        else
        {
            File.Copy(downloadedPath, stagedExePath, overwrite: true);
        }

        ValidatePeExecutable(stagedExePath);

        try
        {
            Directory.Delete(tempWorkDir, recursive: true);
        }
        catch { }

        var pid = Environment.ProcessId;
        var scriptPath = Path.Combine(Path.GetTempPath(), $"unidevui_apply_update_{pid}.ps1");
        var psScript = new StringBuilder();
        psScript.AppendLine("$ErrorActionPreference = 'Stop'");
        psScript.AppendLine($"$targetPid = {pid}");
        psScript.AppendLine($"$currentExe = '{EscapeSingleQuotes(currentExePath)}'");
        psScript.AppendLine($"$stagedExe = '{EscapeSingleQuotes(stagedExePath)}'");
        psScript.AppendLine($"$backupExe = '{EscapeSingleQuotes(currentExePath + ".bak")}'");
        psScript.AppendLine($"$workDir = '{EscapeSingleQuotes(exeDir)}'");
        psScript.AppendLine("for ($i = 0; $i -lt 120; $i++) {");
        psScript.AppendLine("    if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }");
        psScript.AppendLine("    Start-Sleep -Milliseconds 250");
        psScript.AppendLine("}");
        psScript.AppendLine("Start-Sleep -Milliseconds 300");
        psScript.AppendLine("for ($attempt = 0; $attempt -lt 10; $attempt++) {");
        psScript.AppendLine("    try {");
        psScript.AppendLine("        if (Test-Path $backupExe) { Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue }");
        psScript.AppendLine("        if (Test-Path $currentExe) { Move-Item -LiteralPath $currentExe -Destination $backupExe -Force }");
        psScript.AppendLine("        Move-Item -LiteralPath $stagedExe -Destination $currentExe -Force");
        psScript.AppendLine("        if (Test-Path $backupExe) { Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue }");
        psScript.AppendLine("        Start-Process -FilePath $currentExe -WorkingDirectory $workDir");
        psScript.AppendLine("        break");
        psScript.AppendLine("    } catch {");
        psScript.AppendLine("        if ((-not (Test-Path $currentExe)) -and (Test-Path $backupExe)) { Move-Item -LiteralPath $backupExe -Destination $currentExe -Force -ErrorAction SilentlyContinue }");
        psScript.AppendLine("        Start-Sleep -Milliseconds 350");
        psScript.AppendLine("    }");
        psScript.AppendLine("}");
        psScript.AppendLine($"Remove-Item -LiteralPath '{EscapeSingleQuotes(scriptPath)}' -Force -ErrorAction SilentlyContinue");

        File.WriteAllText(scriptPath, psScript.ToString(), new UTF8Encoding(false));

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-WindowStyle");
        psi.ArgumentList.Add("Hidden");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);

        Process.Start(psi);
        log?.Invoke("OK",
            $"Update v{info.LatestVersion} staged. Restarting UniDevUI...",
            $"Update v{info.LatestVersion} siap dipasang. Memulai ulang UniDevUI...");
    }

    private static void ValidatePeExecutable(string exePath)
    {
        var fi = new FileInfo(exePath);
        if (!fi.Exists || fi.Length < 1024 * 64)
        {
            throw new InvalidDataException("Downloaded update file is incomplete or invalid.");
        }
        Span<byte> magic = stackalloc byte[2];
        using var fs = File.OpenRead(exePath);
        if (fs.Read(magic) != 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z')
        {
            throw new InvalidDataException("Downloaded update file is not a valid Windows PE executable.");
        }
    }

    private static string EscapeSingleQuotes(string s) => s.Replace("'", "''", StringComparison.Ordinal);
}
