using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Compressors.Xz;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static class ArchiveService
{
    private const string SevenZipStandaloneUrl = "https://github.com/ip7z/7zip/releases/download/26.06/7zr.exe";

    private static readonly HttpClient DownloadClient = CreateDownloadClient();

    private static HttpClient CreateDownloadClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
        };
        var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("UniDevUI/2.0 (Windows Portable Package Manager)");
        return client;
    }

    public static Task<string> DownloadFileAsync(
        string rawUrl,
        string cacheDir,
        Action<ProgressEvent>? onProgress,
        BiLogger? log,
        CancellationToken ct = default)
        => DownloadFileNamedAsync(rawUrl, cacheDir, null, onProgress, log, ct);

    public static async Task<string> DownloadFileNamedAsync(
        string rawUrl,
        string cacheDir,
        string? preferredName,
        Action<ProgressEvent>? onProgress,
        BiLogger? log,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(cacheDir);
        var tempPart = Path.Combine(cacheDir, $"dl-{RandomHex(6)}.part");

        var tryUrls = new List<string> { rawUrl };
        if (rawUrl.Contains("windows.php.net/downloads/releases/", StringComparison.OrdinalIgnoreCase) &&
            !rawUrl.Contains("windows.php.net/downloads/releases/archives/", StringComparison.OrdinalIgnoreCase))
        {
            var idx = rawUrl.IndexOf("windows.php.net/downloads/releases/", StringComparison.OrdinalIgnoreCase);
            var prefix = rawUrl[..idx];
            var suffix = rawUrl[(idx + "windows.php.net/downloads/releases/".Length)..];
            tryUrls.Add(prefix + "windows.php.net/downloads/releases/archives/" + suffix);
        }

        Exception? lastErr = null;
        for (var i = 0; i < tryUrls.Count; i++)
        {
            var targetUrl = tryUrls[i];
            if (i > 0)
            {
                log?.Invoke("WARN",
                    $"Primary URL not found, trying archive fallback: {targetUrl}",
                    $"URL utama tidak ditemukan, mencoba fallback archive: {targetUrl}");
            }

            try
            {
                var resolvedName = await DownloadSingleAsync(targetUrl, tempPart, onProgress, ct).ConfigureAwait(false);
                var finalName = SanitizeFileName(preferredName);
                if (string.IsNullOrEmpty(finalName))
                {
                    finalName = SanitizeFileName(resolvedName);
                }
                if (string.IsNullOrEmpty(finalName))
                {
                    finalName = FileNameFromUrl(rawUrl);
                }

                var destPath = Path.Combine(cacheDir, finalName);
                File.Move(tempPart, destPath, overwrite: true);
                return destPath;
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(tempPart);
                throw;
            }
            catch (Exception ex)
            {
                lastErr = ex;
                TryDeleteFile(tempPart);
                if (ct.IsCancellationRequested)
                {
                    throw new OperationCanceledException(ct);
                }
            }
        }

        TryDeleteFile(tempPart);
        throw lastErr ?? new InvalidOperationException("Download failed.");
    }

    private static async Task<string> DownloadSingleAsync(
        string targetUrl,
        string partPath,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, targetUrl);
        using var resp = await DownloadClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Server responded HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase})");
        }

        var resolvedName = FileNameFromResponse(resp, targetUrl);
        var total = resp.Content.Headers.ContentLength ?? -1;

        await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var outStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true);

        var buffer = new byte[65536];
        long downloaded = 0;
        var started = Stopwatch.StartNew();
        var lastEmitMs = 0L;

        void Emit(bool force)
        {
            if (onProgress is null)
            {
                return;
            }
            var nowMs = started.ElapsedMilliseconds;
            if (!force && nowMs - lastEmitMs < 150)
            {
                return;
            }
            lastEmitMs = nowMs;
            var elapsedSec = started.Elapsed.TotalSeconds;
            var speed = elapsedSec > 0 ? downloaded / elapsedSec : 0;
            var pct = total > 0 ? Math.Min(100.0, downloaded * 100.0 / total) : -1.0;
            onProgress(new ProgressEvent("download", pct, downloaded, total, speed));
        }

        while (true)
        {
            var read = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }
            await outStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            downloaded += read;
            Emit(force: false);
        }

        await outStream.FlushAsync(ct).ConfigureAwait(false);
        Emit(force: true);
        return resolvedName;
    }

    public static async Task<string> InstallPackageAsync(
        string archivePath,
        string baseDir,
        string appId,
        string version,
        Action<ProgressEvent>? onProgress,
        BiLogger? log,
        CancellationToken ct = default)
    {
        var targetDir = Path.Combine(baseDir, appId, version);
        var stagingRoot = Path.Combine(baseDir, "_staging");
        Directory.CreateDirectory(stagingRoot);

        var stageDir = Path.Combine(stagingRoot, $"{appId}-{version}-{RandomHex(4)}");
        Directory.CreateDirectory(stageDir);

        string? mergedDir = null;
        try
        {
            onProgress?.Invoke(new ProgressEvent("extract", 10, Detail: "Mengekstrak arsip..."));
            var lowerName = archivePath.ToLowerInvariant();

            if (lowerName.EndsWith(".zip", StringComparison.Ordinal))
            {
                await Task.Run(() => ExtractZip(archivePath, stageDir, ct), ct).ConfigureAwait(false);
            }
            else if (lowerName.EndsWith(".tar.gz", StringComparison.Ordinal) || lowerName.EndsWith(".tgz", StringComparison.Ordinal))
            {
                await Task.Run(() => ExtractTarGz(archivePath, stageDir, ct), ct).ConfigureAwait(false);
            }
            else if (lowerName.EndsWith(".tar.xz", StringComparison.Ordinal) || lowerName.EndsWith(".txz", StringComparison.Ordinal))
            {
                await Task.Run(() => ExtractTarXz(archivePath, stageDir, ct), ct).ConfigureAwait(false);
            }
            else if (lowerName.EndsWith(".tar", StringComparison.Ordinal))
            {
                await Task.Run(() => ExtractPlainTar(archivePath, stageDir, ct), ct).ConfigureAwait(false);
            }
            else if (lowerName.EndsWith(".7z", StringComparison.Ordinal))
            {
                await ExtractSevenZipAsync(archivePath, baseDir, stageDir, log, ct).ConfigureAwait(false);
            }
            else if (lowerName.EndsWith(".phar", StringComparison.Ordinal))
            {
                InstallPhar(archivePath, stageDir, appId);
            }
            else if (lowerName.EndsWith(".exe", StringComparison.Ordinal))
            {
                InstallStandaloneExe(archivePath, stageDir, appId);
            }
            else
            {
                throw new NotSupportedException($"Format arsip tidak didukung: {Path.GetFileName(archivePath)}");
            }

            ct.ThrowIfCancellationRequested();
            onProgress?.Invoke(new ProgressEvent("extract", 75, Detail: "Merapikan struktur folder..."));

            var preparedDir = TryUnwrapSingleSubdir(stageDir);

            if (IsRustStandaloneLayout(preparedDir))
            {
                mergedDir = Path.Combine(stagingRoot, $"{appId}-merged-{RandomHex(4)}");
                log?.Invoke("INFO",
                    "Detected Rust standalone component layout, merging into bin/lib...",
                    "Mendeteksi struktur komponen Rust standalone, menggabungkan ke folder bin/lib...");
                MergeRustComponents(preparedDir, mergedDir, ct);
                preparedDir = mergedDir;
            }

            var parentTarget = Path.GetDirectoryName(targetDir);
            if (!string.IsNullOrEmpty(parentTarget))
            {
                Directory.CreateDirectory(parentTarget);
            }
            DeleteDirectoryRobust(targetDir);
            MoveDirectoryContents(preparedDir, targetDir);

            if (string.Equals(appId, "python", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(targetDir, "python.exe")))
            {
                var pipBat = Path.Combine(targetDir, "pip.bat");
                File.WriteAllText(pipBat, "@echo off\r\n\"%~dp0python.exe\" -m pip %*\r\n", new UTF8Encoding(false));
            }

            onProgress?.Invoke(new ProgressEvent("extract", 100, Detail: "Selesai"));
            return targetDir;
        }
        finally
        {
            DeleteDirectoryRobust(stageDir);
            if (!string.IsNullOrEmpty(mergedDir))
            {
                DeleteDirectoryRobust(mergedDir);
            }
        }
    }

    public static string ResolveBinDir(string installDir, string? configuredSubdir, string? binaryName)
    {
        var subdir = (configuredSubdir ?? string.Empty).Trim();
        var binName = (binaryName ?? string.Empty).Trim();

        if (!string.IsNullOrEmpty(subdir))
        {
            var candidate = Path.Combine(installDir, subdir.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(candidate) && (string.IsNullOrEmpty(binName) || File.Exists(Path.Combine(candidate, binName))))
            {
                return candidate;
            }
        }

        if (!string.IsNullOrEmpty(binName))
        {
            string[] probes =
            [
                installDir,
                Path.Combine(installDir, "bin"),
                Path.Combine(installDir, "cmd"),
                Path.Combine(installDir, "x64"),
                Path.Combine(installDir, "mingw64", "bin"),
                Path.Combine(installDir, "usr", "bin"),
            ];
            foreach (var dir in probes)
            {
                if (File.Exists(Path.Combine(dir, binName)))
                {
                    return dir;
                }
            }
        }

        return !string.IsNullOrEmpty(subdir)
            ? Path.Combine(installDir, subdir.Replace('/', Path.DirectorySeparatorChar))
            : installDir;
    }

    public static void ExtractNamedExesFromZip(string zipPath, string destDir, IReadOnlySet<string> wantedBaseNames)
    {
        Directory.CreateDirectory(destDir);
        using var archive = ZipFile.OpenRead(zipPath);
        var extracted = 0;

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }
            var baseName = Path.GetFileName(entry.FullName.Replace('\\', '/'));
            if (!wantedBaseNames.Contains(baseName))
            {
                continue;
            }
            var outPath = Path.Combine(destDir, baseName);
            var tmpPath = outPath + ".tmp";
            using (var src = entry.Open())
            using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }
            File.Move(tmpPath, outPath, overwrite: true);
            extracted++;
        }

        if (extracted == 0)
        {
            throw new InvalidOperationException($"No expected executables found inside {Path.GetFileName(zipPath)}");
        }
    }

    public static string SafeJoin(string baseDir, string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath))
        {
            throw new InvalidOperationException("Empty archive entry path.");
        }
        var normalized = entryPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        var trimmed = normalized.TrimStart(Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized) || (trimmed.Length >= 2 && trimmed[1] == ':'))
        {
            throw new InvalidOperationException($"Unsafe absolute path detected in archive: {entryPath}");
        }

        var fullBase = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = Path.GetFullPath(Path.Combine(fullBase, normalized));
        if (!candidate.Equals(fullBase, StringComparison.OrdinalIgnoreCase) &&
            !candidate.StartsWith(fullBase + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Path traversal detected in archive: {entryPath}");
        }
        return candidate;
    }

    public static void DeleteDirectoryRobust(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return;
        }
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var attrs = File.GetAttributes(file);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
                }
            }
            foreach (var subDir in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories))
            {
                var attrs = File.GetAttributes(subDir);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(subDir, attrs & ~FileAttributes.ReadOnly);
                }
            }
        }
        catch
        {
            // Best-effort attribute clearing before deletion.
        }
        Directory.Delete(dir, recursive: true);
    }

    private static void ExtractZip(string archivePath, string destDir, CancellationToken ct)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var target = SafeJoin(destDir, entry.FullName);
            if (string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }
            using var src = entry.Open();
            using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
            src.CopyTo(dst);
        }
    }

    private static void ExtractTarGz(string archivePath, string destDir, CancellationToken ct)
    {
        using var fs = File.OpenRead(archivePath);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        ExtractTarStream(gz, destDir, ct);
    }

    private static void ExtractTarXz(string archivePath, string destDir, CancellationToken ct)
    {
        using var fs = File.OpenRead(archivePath);
        using var xz = new XZStream(fs);
        ExtractTarStream(xz, destDir, ct);
    }

    private static void ExtractPlainTar(string archivePath, string destDir, CancellationToken ct)
    {
        using var fs = File.OpenRead(archivePath);
        ExtractTarStream(fs, destDir, ct);
    }

    private static void ExtractTarStream(Stream tarStream, string destDir, CancellationToken ct)
    {
        using var reader = new TarReader(tarStream, leaveOpen: true);
        TarEntry? entry;
        while ((entry = reader.GetNextEntry()) is not null)
        {
            ct.ThrowIfCancellationRequested();
            var rawName = entry.Name;
            if (string.IsNullOrWhiteSpace(rawName) || rawName == "." || rawName == "./")
            {
                continue;
            }
            var target = SafeJoin(destDir, rawName);

            switch (entry.EntryType)
            {
                case TarEntryType.Directory:
                    Directory.CreateDirectory(target);
                    break;
                case TarEntryType.RegularFile:
                case TarEntryType.V7RegularFile:
                    var parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }
                    if (entry.DataStream is not null)
                    {
                        using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
                        entry.DataStream.CopyTo(dst);
                    }
                    else
                    {
                        using var _ = File.Create(target);
                    }
                    break;
                case TarEntryType.SymbolicLink:
                    try
                    {
                        var linkParent = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(linkParent))
                        {
                            Directory.CreateDirectory(linkParent);
                        }
                        if (!string.IsNullOrWhiteSpace(entry.LinkName))
                        {
                            File.CreateSymbolicLink(target, entry.LinkName);
                        }
                    }
                    catch
                    {
                        // Symlink creation may require Developer Mode on Windows; skip gracefully.
                    }
                    break;
            }
        }
    }

    private static async Task ExtractSevenZipAsync(
        string archivePath,
        string baseDir,
        string destDir,
        BiLogger? log,
        CancellationToken ct)
    {
        try
        {
            await Task.Run(() =>
            {
                using var archive = SevenZipArchive.OpenArchive(archivePath);
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(entry.Key))
                    {
                        continue;
                    }
                    var target = SafeJoin(destDir, entry.Key);
                    if (entry.IsDirectory)
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    var parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }
                    using var src = entry.OpenEntryStream();
                    using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
                    src.CopyTo(dst);
                }
            }, ct).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fallback to external 7zr.exe helper if SharpCompress fails on a specific archive variant.
        }

        var sevenExe = FindSevenZipBinary(baseDir);
        if (string.IsNullOrEmpty(sevenExe))
        {
            log?.Invoke("INFO",
                "7zr.exe helper not found for .7z extraction, downloading standalone 7zr.exe...",
                "Mencari helper 7zr.exe untuk ekstrak .7z, mengunduh standalone 7zr.exe...");
            var cacheDir = Path.Combine(baseDir, "_cache");
            sevenExe = await DownloadFileAsync(SevenZipStandaloneUrl, cacheDir, null, log, ct).ConfigureAwait(false);
        }

        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = sevenExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }
        };
        proc.StartInfo.ArgumentList.Add("x");
        proc.StartInfo.ArgumentList.Add(archivePath);
        proc.StartInfo.ArgumentList.Add("-o" + destDir);
        proc.StartInfo.ArgumentList.Add("-y");

        proc.Start();
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        var outText = await stdoutTask.ConfigureAwait(false) + await stderrTask.ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"Gagal mengekstrak .7z ({Path.GetFileName(sevenExe)}): exit {proc.ExitCode}\n{outText}");
        }
    }

    private static string FindSevenZipBinary(string baseDir)
    {
        var candidates = new List<string>();
        var sevenDir = Path.Combine(baseDir, "7zip");
        if (Directory.Exists(sevenDir))
        {
            foreach (var sub in Directory.EnumerateDirectories(sevenDir))
            {
                candidates.Add(Path.Combine(sub, "7zr.exe"));
            }
        }
        candidates.Add(Path.Combine(baseDir, "_cache", "7zr.exe"));
        candidates.Add(@"C:\Program Files\7-Zip\7z.exe");

        foreach (var cand in candidates)
        {
            if (File.Exists(cand))
            {
                return cand;
            }
        }

        foreach (var name in new[] { "7z.exe", "7za.exe", "7zr.exe" })
        {
            var found = FindInPath(name);
            if (!string.IsNullOrEmpty(found))
            {
                return found;
            }
        }
        return string.Empty;
    }

    private static string FindInPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var cand = Path.Combine(dir.Trim('"'), fileName);
            if (File.Exists(cand))
            {
                return cand;
            }
        }
        return string.Empty;
    }

    private static void InstallPhar(string archivePath, string stageDir, string appId)
    {
        var baseName = Path.GetFileName(archivePath);
        var destPhar = Path.Combine(stageDir, baseName);
        File.Copy(archivePath, destPhar, overwrite: true);
        if (string.Equals(appId, "composer", StringComparison.OrdinalIgnoreCase) ||
            baseName.Contains("composer", StringComparison.OrdinalIgnoreCase))
        {
            var batPath = Path.Combine(stageDir, "composer.bat");
            var batContent = $"@echo off\r\nphp \"%~dp0{baseName}\" %*\r\n";
            File.WriteAllText(batPath, batContent, new UTF8Encoding(false));
        }
    }

    private static void InstallStandaloneExe(string archivePath, string stageDir, string appId)
    {
        var baseName = Path.GetFileName(archivePath);
        var destExe = Path.Combine(stageDir, baseName);
        File.Copy(archivePath, destExe, overwrite: true);
        if (string.Equals(appId, "7zip", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(baseName, "7z.exe", StringComparison.OrdinalIgnoreCase))
        {
            var batPath = Path.Combine(stageDir, "7z.bat");
            var batContent = $"@echo off\r\n\"%~dp0{baseName}\" %*\r\n";
            File.WriteAllText(batPath, batContent, new UTF8Encoding(false));
        }
    }

    private static bool IsRustStandaloneLayout(string dir) =>
        File.Exists(Path.Combine(dir, "components")) &&
        File.Exists(Path.Combine(dir, "rustc", "bin", "rustc.exe"));

    private static void MergeRustComponents(string srcDir, string dstDir, CancellationToken ct)
    {
        Directory.CreateDirectory(dstDir);
        var skipFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "manifest.in",
            "rust-installer-version",
            "components",
            "install.sh",
        };

        foreach (var compDir in Directory.EnumerateDirectories(srcDir))
        {
            ct.ThrowIfCancellationRequested();
            var compName = Path.GetFileName(compDir);
            if (compName.StartsWith("rust-docs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var dir in Directory.EnumerateDirectories(compDir, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(compDir, dir);
                Directory.CreateDirectory(Path.Combine(dstDir, rel));
            }

            foreach (var file in Directory.EnumerateFiles(compDir, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var rel = Path.GetRelativePath(compDir, file);
                var relParent = Path.GetDirectoryName(rel);
                if (string.IsNullOrEmpty(relParent) && skipFiles.Contains(Path.GetFileName(file)))
                {
                    continue;
                }
                var target = Path.Combine(dstDir, rel);
                var targetParent = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(targetParent))
                {
                    Directory.CreateDirectory(targetParent);
                }
                File.Move(file, target, overwrite: true);
            }
        }
    }

    private static string TryUnwrapSingleSubdir(string dir)
    {
        var entries = Directory.GetFileSystemEntries(dir);
        if (entries.Length == 1 && Directory.Exists(entries[0]))
        {
            return entries[0];
        }
        return dir;
    }

    private static void MoveDirectoryContents(string srcDir, string dstDir)
    {
        try
        {
            Directory.Move(srcDir, dstDir);
            return;
        }
        catch
        {
            // Fallback to recursive copy/move across volumes or locked entries.
        }

        Directory.CreateDirectory(dstDir);
        foreach (var dir in Directory.EnumerateDirectories(srcDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcDir, dir);
            Directory.CreateDirectory(Path.Combine(dstDir, rel));
        }

        foreach (var file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcDir, file);
            var target = Path.Combine(dstDir, rel);
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }
            File.Copy(file, target, overwrite: true);
        }
    }

    private static string FileNameFromResponse(HttpResponseMessage resp, string fallbackUrl)
    {
        var cd = resp.Content.Headers.ContentDisposition;
        if (cd is not null)
        {
            var raw = cd.FileNameStar ?? cd.FileName;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var sanitized = SanitizeFileName(raw.Trim('"'));
                if (!string.IsNullOrEmpty(sanitized))
                {
                    return sanitized;
                }
            }
        }

        var finalUri = resp.RequestMessage?.RequestUri?.ToString();
        if (!string.IsNullOrWhiteSpace(finalUri))
        {
            var sanitized = SanitizeFileName(FileNameFromUrl(finalUri));
            if (!string.IsNullOrEmpty(sanitized))
            {
                return sanitized;
            }
        }

        return FileNameFromUrl(fallbackUrl);
    }

    private static string FileNameFromUrl(string rawUrl)
    {
        var noQuery = rawUrl.Split('?')[0].TrimEnd('/');
        var idx = noQuery.LastIndexOf('/');
        var baseName = idx >= 0 ? noQuery[(idx + 1)..] : noQuery;
        return string.IsNullOrWhiteSpace(baseName) ? "package.archive" : baseName;
    }

    private static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }
        var baseName = Path.GetFileName(name.Trim());
        if (string.IsNullOrEmpty(baseName) || baseName == "." || baseName == "..")
        {
            return string.Empty;
        }
        return baseName;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }

    private static string RandomHex(int byteCount)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteCount);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
