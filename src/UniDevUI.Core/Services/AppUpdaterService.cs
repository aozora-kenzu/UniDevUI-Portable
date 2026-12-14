using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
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
    string StatusMessage,
    string ChecksumAssetUrl = "",
    string ExpectedSha256 = "");

public static class AppUpdaterService
{
    public const string RepoSlug = "aozora-kenzu/UniDevUI-Portable";
    public const string RepoUrl = "https://github.com/aozora-kenzu/UniDevUI-Portable";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/aozora-kenzu/UniDevUI-Portable/releases/latest";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient() =>
        HttpClientFactory.Create(
            TimeSpan.FromSeconds(20),
            "UniDevUI/2.0 (Portable Self-Updater)",
            acceptHeader: "application/vnd.github+json");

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

        var (assetUrl, assetName, assetSize, expectedSha256, checksumAssetUrl) = SelectBestPortableAsset(root);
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
            string.Empty,
            checksumAssetUrl,
            expectedSha256);
    }

    /// <summary>
    /// Selects the single root-level update executable from a downloaded release ZIP archive.
    /// Rejects archives missing the expected executable, containing multiple .exe entries, or nesting it in a subdirectory.
    /// </summary>
    public static ZipArchiveEntry SelectUpdateExeEntry(ZipArchive archive, string expectedFileName = "UniDevUI.exe")
    {
        ArgumentNullException.ThrowIfNull(archive);
        var exeEntries = archive.Entries
            .Where(e => !string.IsNullOrEmpty(e.Name) && e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (exeEntries.Count == 0)
        {
            throw new InvalidDataException($"Downloaded update ZIP does not contain {expectedFileName}.");
        }
        if (exeEntries.Count > 1)
        {
            throw new InvalidDataException("Downloaded update ZIP contains multiple .exe binaries.");
        }

        var entry = exeEntries[0];
        var normalizedPath = entry.FullName.Replace('\\', '/').TrimStart('/');
        if (!string.Equals(normalizedPath, expectedFileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Unexpected update executable path in ZIP: '{entry.FullName}' (expected root '{expectedFileName}').");
        }
        return entry;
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

    private static (string Url, string Name, long Size, string DigestSha256, string ChecksumAssetUrl) SelectBestPortableAsset(JsonElement releaseRoot)
    {
        if (!releaseRoot.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return (string.Empty, string.Empty, 0, string.Empty, string.Empty);
        }

        string bestExeUrl = string.Empty, bestExeName = string.Empty, bestExeDigest = string.Empty;
        long bestExeSize = 0;
        string bestZipUrl = string.Empty, bestZipName = string.Empty, bestZipDigest = string.Empty;
        long bestZipSize = 0;

        var checksumAssets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var np) ? (np.GetString() ?? string.Empty).Trim() : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var up) ? (up.GetString() ?? string.Empty).Trim() : string.Empty;
            var size = asset.TryGetProperty("size", out var sp) && sp.TryGetInt64(out var sVal) ? sVal : 0;
            var digest = asset.TryGetProperty("digest", out var dp) ? (dp.GetString() ?? string.Empty).Trim() : string.Empty;
            if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                digest = digest["sha256:".Length..].Trim().ToLowerInvariant();
            }
            else
            {
                digest = string.Empty;
            }

            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
            {
                continue;
            }

            if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("checksums.txt", StringComparison.OrdinalIgnoreCase))
            {
                checksumAssets[name] = url;
                continue;
            }

            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(bestExeUrl) || name.Contains("UniDevUI", StringComparison.OrdinalIgnoreCase))
                {
                    bestExeUrl = url;
                    bestExeName = name;
                    bestExeSize = size;
                    bestExeDigest = digest;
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
                bestZipDigest = digest;
            }
        }

        var chosenName = !string.IsNullOrEmpty(bestExeUrl) ? bestExeName : bestZipName;
        var checksumUrl = string.Empty;
        if (!string.IsNullOrEmpty(chosenName))
        {
            if (checksumAssets.TryGetValue(chosenName + ".sha256", out var perFileUrl))
            {
                checksumUrl = perFileUrl;
            }
            else if (checksumAssets.TryGetValue("SHA256SUMS.txt", out var sumsUrl))
            {
                checksumUrl = sumsUrl;
            }
            else if (checksumAssets.TryGetValue("checksums.txt", out var chkUrl))
            {
                checksumUrl = chkUrl;
            }
        }

        return !string.IsNullOrEmpty(bestExeUrl)
            ? (bestExeUrl, bestExeName, bestExeSize, bestExeDigest, checksumUrl)
            : (bestZipUrl, bestZipName, bestZipSize, bestZipDigest, checksumUrl);
    }

    public static string ParseSha256FromChecksumFile(string content, string targetFileName)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        var lines = content.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            var candidateHash = parts[0].Trim();
            if (!IsValidSha256Hex(candidateHash)) continue;

            if (parts.Length == 1 && lines.Length == 1)
            {
                return candidateHash.ToLowerInvariant();
            }

            if (parts.Length >= 2)
            {
                var filePart = parts[^1].Trim().TrimStart('*');
                var basePart = Path.GetFileName(filePart);
                if (string.Equals(basePart, targetFileName, StringComparison.OrdinalIgnoreCase))
                {
                    return candidateHash.ToLowerInvariant();
                }
            }
        }

        return string.Empty;
    }

    private static bool IsValidSha256Hex(string s)
    {
        if (s.Length != 64) return false;
        foreach (var ch in s)
        {
            var isHex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F');
            if (!isHex) return false;
        }
        return true;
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

        var expectedSha256 = (info.ExpectedSha256 ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(expectedSha256) && !string.IsNullOrWhiteSpace(info.ChecksumAssetUrl))
        {
            using var chkReq = new HttpRequestMessage(HttpMethod.Get, info.ChecksumAssetUrl);
            using var chkResp = await Http.SendAsync(chkReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            chkResp.EnsureSuccessStatusCode();
            var chkText = await chkResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            expectedSha256 = ParseSha256FromChecksumFile(chkText, info.AssetName);
        }

        if (!IsValidSha256Hex(expectedSha256))
        {
            throw new InvalidDataException("Release does not provide a valid SHA-256 checksum; update aborted for security.");
        }

        var exeDir = Path.GetDirectoryName(currentExePath)!;
        var tempWorkDir = Path.Combine(Path.GetTempPath(), $"UniDevUI_Update_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempWorkDir);
        var stagedExePath = currentExePath + ".new";
        var scriptLaunched = false;

        try
        {
            log?.Invoke("INFO",
                $"Downloading UniDevUI v{info.LatestVersion} ({info.AssetName})...",
                $"Mengunduh UniDevUI v{info.LatestVersion} ({info.AssetName})...");

            var downloadedPath = await ArchiveService.DownloadFileNamedAsync(
                info.AssetUrl,
                tempWorkDir,
                info.AssetName,
                onProgress,
                log,
                maxBytes: 256L * 1024 * 1024,
                expectedSha256: expectedSha256,
                expectedSize: info.AssetSize > 0 ? info.AssetSize : null,
                ct: ct).ConfigureAwait(false);

            log?.Invoke("OK",
                $"SHA-256 integrity verified ({expectedSha256[..12]}...).",
                $"Integritas SHA-256 terverifikasi ({expectedSha256[..12]}...).");

            if (downloadedPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var archive = ZipFile.OpenRead(downloadedPath);
                var exeEntry = SelectUpdateExeEntry(archive);
                exeEntry.ExtractToFile(stagedExePath, overwrite: true);
            }
            else
            {
                File.Copy(downloadedPath, stagedExePath, overwrite: true);
                ArchiveService.VerifyFileIntegrity(stagedExePath, expectedSha256, info.AssetSize > 0 ? info.AssetSize : null);
            }

            ValidatePeExecutable(stagedExePath);
            VerifyAuthenticodeIfSigned(stagedExePath, log);

            var pid = Environment.ProcessId;
            var scriptPath = Path.Combine(Path.GetTempPath(), $"unidevui_apply_update_{pid}.ps1");
            var psScript = BuildUpdateApplyScript(pid, currentExePath, stagedExePath, currentExePath + ".bak", exeDir, scriptPath);

            File.WriteAllText(scriptPath, psScript, new UTF8Encoding(false));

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

            var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to launch PowerShell updater process.");
            proc.Dispose();
            scriptLaunched = true;
            log?.Invoke("OK",
                $"Update v{info.LatestVersion} staged. Restarting UniDevUI...",
                $"Update v{info.LatestVersion} siap dipasang. Memulai ulang UniDevUI...");
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempWorkDir))
                {
                    Directory.Delete(tempWorkDir, recursive: true);
                }
            }
            catch { }

            if (!scriptLaunched)
            {
                try
                {
                    if (File.Exists(stagedExePath))
                    {
                        File.Delete(stagedExePath);
                    }
                }
                catch { }
            }
        }
    }

    public static string BuildUpdateApplyScript(
        int pid,
        string currentExePath,
        string stagedExePath,
        string backupExePath,
        string workDir,
        string scriptPath)
    {
        var psScript = new StringBuilder();
        psScript.AppendLine("$ErrorActionPreference = 'Stop'");
        psScript.AppendLine($"$targetPid = {pid}");
        psScript.AppendLine($"$currentExe = '{EscapeSingleQuotes(currentExePath)}'");
        psScript.AppendLine($"$stagedExe = '{EscapeSingleQuotes(stagedExePath)}'");
        psScript.AppendLine($"$backupExe = '{EscapeSingleQuotes(backupExePath)}'");
        psScript.AppendLine($"$workDir = '{EscapeSingleQuotes(workDir)}'");
        psScript.AppendLine("for ($i = 0; $i -lt 120; $i++) {");
        psScript.AppendLine("    if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }");
        psScript.AppendLine("    Start-Sleep -Milliseconds 250");
        psScript.AppendLine("}");
        psScript.AppendLine("Start-Sleep -Milliseconds 300");
        psScript.AppendLine("$updated = $false");
        psScript.AppendLine("$lastError = ''");
        psScript.AppendLine("for ($attempt = 0; $attempt -lt 10; $attempt++) {");
        psScript.AppendLine("    try {");
        psScript.AppendLine("        if (Test-Path -LiteralPath $backupExe) { Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue }");
        psScript.AppendLine("        if (Test-Path -LiteralPath $currentExe) { Move-Item -LiteralPath $currentExe -Destination $backupExe -Force }");
        psScript.AppendLine("        Copy-Item -LiteralPath $stagedExe -Destination $currentExe -Force");
        psScript.AppendLine("        $selfTest = Start-Process -FilePath $currentExe -ArgumentList '--self-test' -WorkingDirectory $workDir -PassThru -Wait -WindowStyle Hidden");
        psScript.AppendLine("        if ($selfTest.ExitCode -ne 0) { throw \"New binary failed self-test with exit code $($selfTest.ExitCode)\" }");
        psScript.AppendLine("        $launched = Start-Process -FilePath $currentExe -WorkingDirectory $workDir -PassThru");
        psScript.AppendLine("        Start-Sleep -Seconds 2");
        psScript.AppendLine("        if ($launched.HasExited -and $launched.ExitCode -ne 0) { throw \"New binary exited unexpectedly with code $($launched.ExitCode)\" }");
        psScript.AppendLine("        if (Test-Path -LiteralPath $backupExe) { Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue }");
        psScript.AppendLine("        if (Test-Path -LiteralPath $stagedExe) { Remove-Item -LiteralPath $stagedExe -Force -ErrorAction SilentlyContinue }");
        psScript.AppendLine("        $updated = $true");
        psScript.AppendLine("        break");
        psScript.AppendLine("    } catch {");
        psScript.AppendLine("        $lastError = $_.Exception.Message");
        psScript.AppendLine("        if (Test-Path -LiteralPath $backupExe) {");
        psScript.AppendLine("            if (Test-Path -LiteralPath $currentExe) { Remove-Item -LiteralPath $currentExe -Force -ErrorAction SilentlyContinue }");
        psScript.AppendLine("            Move-Item -LiteralPath $backupExe -Destination $currentExe -Force -ErrorAction SilentlyContinue");
        psScript.AppendLine("        }");
        psScript.AppendLine("        Start-Sleep -Milliseconds 350");
        psScript.AppendLine("    }");
        psScript.AppendLine("}");
        psScript.AppendLine("if (-not $updated) {");
        psScript.AppendLine("    if (Test-Path -LiteralPath $stagedExe) { Remove-Item -LiteralPath $stagedExe -Force -ErrorAction SilentlyContinue }");
        psScript.AppendLine("    try {");
        psScript.AppendLine("        $dataDir = Join-Path $workDir 'data'");
        psScript.AppendLine("        New-Item -ItemType Directory -Path $dataDir -Force | Out-Null");
        psScript.AppendLine("        $errFile = Join-Path $dataDir 'update_error.log'");
        psScript.AppendLine("        \"[$(Get-Date -Format 'o')] Update failed and rolled back: $lastError\" | Add-Content -LiteralPath $errFile -Encoding UTF8");
        psScript.AppendLine("    } catch {}");
        psScript.AppendLine("    if (Test-Path -LiteralPath $currentExe) { Start-Process -FilePath $currentExe -WorkingDirectory $workDir }");
        psScript.AppendLine("}");
        psScript.AppendLine($"Remove-Item -LiteralPath '{EscapeSingleQuotes(scriptPath)}' -Force -ErrorAction SilentlyContinue");
        return psScript.ToString();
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

    private static void VerifyAuthenticodeIfSigned(string exePath, BiLogger? log)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var fileInfo = new WinTrustFileInfo(exePath);
        var trustData = new WinTrustData(fileInfo);
        try
        {
            var actionGuid = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var result = WinVerifyTrust(IntPtr.Zero, actionGuid, ref trustData);
            const uint TrustENoSignature = 0x800B0100;
            if (result == 0)
            {
                log?.Invoke("OK", "Authenticode signature verified.", "Tanda tangan Authenticode terverifikasi.");
            }
            else if (result == TrustENoSignature)
            {
                log?.Invoke("INFO",
                    "Release binary is unsigned; SHA-256 checksum verified.",
                    "Binary rilis tidak memiliki sertifikat Authenticode; SHA-256 terverifikasi.");
            }
            else
            {
                throw new InvalidDataException($"Authenticode verification failed (0x{result:X8}).");
            }
        }
        finally
        {
            trustData.Dispose();
            fileInfo.Dispose();
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WinTrustData pWVTData);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class WinTrustFileInfo : IDisposable
    {
        public uint StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>();
        public IntPtr FilePath;
        public IntPtr FileHandle = IntPtr.Zero;
        public IntPtr KnownSubject = IntPtr.Zero;

        public WinTrustFileInfo(string path) => FilePath = Marshal.StringToCoTaskMemAuto(path);
        public void Dispose()
        {
            if (FilePath != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(FilePath);
                FilePath = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData : IDisposable
    {
        public uint StructSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SIPClientData;
        public uint UIChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfoPtr;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr URLReference;
        public uint ProvFlags;
        public uint UIContext;
        public IntPtr SignatureSettings;

        public WinTrustData(WinTrustFileInfo fileInfo)
        {
            StructSize = (uint)Marshal.SizeOf<WinTrustData>();
            PolicyCallbackData = IntPtr.Zero;
            SIPClientData = IntPtr.Zero;
            UIChoice = 2; // WTD_UI_NONE
            RevocationChecks = 0; // WTD_REVOKE_NONE
            UnionChoice = 1; // WTD_CHOICE_FILE
            FileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, FileInfoPtr, false);
            StateAction = 0; // WTD_STATEACTION_IGNORE
            StateData = IntPtr.Zero;
            URLReference = IntPtr.Zero;
            ProvFlags = 0x00000080; // WTD_CACHE_ONLY_URL_RETRIEVAL
            UIContext = 0;
            SignatureSettings = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (FileInfoPtr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(FileInfoPtr);
                FileInfoPtr = IntPtr.Zero;
            }
        }
    }
}
