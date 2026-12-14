using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class ArchiveServiceTests
{
    [Fact]
    public void SafeJoinRejectsTraversalAndAbsolutePaths()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "unidevui-safejoin-test");

        Assert.Throws<InvalidOperationException>(() => ArchiveService.SafeJoin(baseDir, "../evil.txt"));
        Assert.Throws<InvalidOperationException>(() => ArchiveService.SafeJoin(baseDir, @"foo\..\..\evil.txt"));
        Assert.Throws<InvalidOperationException>(() => ArchiveService.SafeJoin(baseDir, @"C:\Windows\System32\cmd.exe"));
        Assert.Throws<InvalidOperationException>(() => ArchiveService.SafeJoin(baseDir, "/etc/passwd"));

        var valid = ArchiveService.SafeJoin(baseDir, "node-v24/bin/node.exe");
        Assert.StartsWith(Path.GetFullPath(baseDir), valid, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InstallPackageUnwrapsSingleSubdirFromZip()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-zip-");
        try
        {
            var zipPath = Path.Combine(tempDir.FullName, "node-v24.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("node-v24.0.0-win-x64/node.exe");
                using var s = entry.Open();
                s.Write("NODE_BIN"u8);
            }

            var baseDir = Path.Combine(tempDir.FullName, "out");
            var installed = await ArchiveService.InstallPackageAsync(zipPath, baseDir, "node", "24.0.0", null, null);

            Assert.True(File.Exists(Path.Combine(installed, "node.exe")));
            Assert.False(Directory.Exists(Path.Combine(installed, "node-v24.0.0-win-x64")));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public async Task InstallPackageExtractsTarGzAndCreatesPythonPipWrapper()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-targz-");
        try
        {
            var tgzPath = Path.Combine(tempDir.FullName, "cpython.tar.gz");
            using (var fs = File.Create(tgzPath))
            using (var gz = new GZipStream(fs, CompressionMode.Compress))
            using (var tar = new TarWriter(gz, TarEntryFormat.Pax))
            {
                var entry = new PaxTarEntry(TarEntryType.RegularFile, "python/python.exe")
                {
                    DataStream = new MemoryStream("PY_BIN"u8.ToArray())
                };
                tar.WriteEntry(entry);
            }

            var baseDir = Path.Combine(tempDir.FullName, "out");
            var installed = await ArchiveService.InstallPackageAsync(tgzPath, baseDir, "python", "3.14.0", null, null);

            Assert.True(File.Exists(Path.Combine(installed, "python.exe")));
            var pipBat = Path.Combine(installed, "pip.bat");
            Assert.True(File.Exists(pipBat));
            Assert.Contains("python.exe", File.ReadAllText(pipBat));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public async Task InstallPackageCreatesComposerAnd7ZipWrappers()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-wrappers-");
        try
        {
            var pharPath = Path.Combine(tempDir.FullName, "composer.phar");
            File.WriteAllText(pharPath, "PHAR");

            var exePath = Path.Combine(tempDir.FullName, "7zr.exe");
            File.WriteAllText(exePath, "7ZR");

            var baseDir = Path.Combine(tempDir.FullName, "out");
            var compDir = await ArchiveService.InstallPackageAsync(pharPath, baseDir, "composer", "2.11.3", null, null);
            var sevenDir = await ArchiveService.InstallPackageAsync(exePath, baseDir, "7zip", "26.06", null, null);

            Assert.True(File.Exists(Path.Combine(compDir, "composer.phar")));
            Assert.True(File.Exists(Path.Combine(compDir, "composer.bat")));
            Assert.Contains("composer.phar", File.ReadAllText(Path.Combine(compDir, "composer.bat")));

            Assert.True(File.Exists(Path.Combine(sevenDir, "7zr.exe")));
            Assert.True(File.Exists(Path.Combine(sevenDir, "7z.bat")));
            Assert.Contains("7zr.exe", File.ReadAllText(Path.Combine(sevenDir, "7z.bat")));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public async Task InstallPackageMergesRustStandaloneComponentLayout()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-rust-");
        try
        {
            var tgzPath = Path.Combine(tempDir.FullName, "rust.tar.gz");
            using (var fs = File.Create(tgzPath))
            using (var gz = new GZipStream(fs, CompressionMode.Compress))
            using (var tar = new TarWriter(gz, TarEntryFormat.Pax))
            {
                void AddFile(string name, string content)
                {
                    var e = new PaxTarEntry(TarEntryType.RegularFile, name)
                    {
                        DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content))
                    };
                    tar.WriteEntry(e);
                }

                AddFile("rust-1.100.0/components", "rustc\ncargo\nrust-docs\n");
                AddFile("rust-1.100.0/rustc/bin/rustc.exe", "RUSTC");
                AddFile("rust-1.100.0/rustc/manifest.in", "skip");
                AddFile("rust-1.100.0/cargo/bin/cargo.exe", "CARGO");
                AddFile("rust-1.100.0/rust-docs/share/doc.html", "DOCS");
            }

            var baseDir = Path.Combine(tempDir.FullName, "out");
            var installed = await ArchiveService.InstallPackageAsync(tgzPath, baseDir, "rust", "1.100.0", null, null);

            Assert.True(File.Exists(Path.Combine(installed, "bin", "rustc.exe")));
            Assert.True(File.Exists(Path.Combine(installed, "bin", "cargo.exe")));
            Assert.False(File.Exists(Path.Combine(installed, "manifest.in")));
            Assert.False(Directory.Exists(Path.Combine(installed, "share")));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public void ResolveBinDirAndExtractNamedExesFromZipWork()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-binresolve-");
        try
        {
            var installDir = Path.Combine(tempDir.FullName, "git", "2.56.1");
            var cmdDir = Path.Combine(installDir, "cmd");
            Directory.CreateDirectory(cmdDir);
            File.WriteAllText(Path.Combine(cmdDir, "git.exe"), "GIT");

            var resolved = ArchiveService.ResolveBinDir(installDir, string.Empty, "git.exe");
            Assert.Equal(cmdDir, resolved);

            var zipPath = Path.Combine(tempDir.FullName, "bun.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("bun-windows-x64/bun.exe");
                using var s = entry.Open();
                s.Write("BUN"u8);
            }
            var destDir = Path.Combine(tempDir.FullName, "bun-bin");
            ArchiveService.ExtractNamedExesFromZip(zipPath, destDir, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bun.exe" });
            Assert.True(File.Exists(Path.Combine(destDir, "bun.exe")));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public async Task VerifyFileIntegrityAndTarLinkValidationRejectTamperedOrEscapingInputs()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-sec-");
        try
        {
            var payload = "UNIDEVUI-TEST-PAYLOAD"u8.ToArray();
            var samplePath = Path.Combine(tempDir.FullName, "sample.bin");
            File.WriteAllBytes(samplePath, payload);
            var actualHash = ArchiveService.ComputeSha256Hex(samplePath);

            ArchiveService.VerifyFileIntegrity(samplePath, actualHash, payload.Length);
            ArchiveService.VerifyFileIntegrity(samplePath, $"sha256:{actualHash.ToUpperInvariant()}", payload.Length);

            Assert.Throws<InvalidDataException>(() =>
                ArchiveService.VerifyFileIntegrity(samplePath, new string('0', 64), payload.Length));
            Assert.Throws<InvalidDataException>(() =>
                ArchiveService.VerifyFileIntegrity(samplePath, actualHash, payload.Length + 5));

            var destRoot = Path.Combine(tempDir.FullName, "dest");
            Directory.CreateDirectory(destRoot);
            Assert.Throws<InvalidOperationException>(() =>
                ArchiveService.ValidateTarLinkTarget(destRoot, Path.Combine(destRoot, "sub", "link"), @"C:\Windows\System32\cmd.exe"));
            Assert.Throws<InvalidOperationException>(() =>
                ArchiveService.ValidateTarLinkTarget(destRoot, Path.Combine(destRoot, "sub", "link"), "../../outside.txt"));
            ArchiveService.ValidateTarLinkTarget(destRoot, Path.Combine(destRoot, "sub", "link"), "../ok.txt");

            var maliciousTar = Path.Combine(tempDir.FullName, "evil-sym.tar.gz");
            using (var fs = File.Create(maliciousTar))
            using (var gz = new GZipStream(fs, CompressionMode.Compress))
            using (var tar = new TarWriter(gz, TarEntryFormat.Pax))
            {
                var sym = new PaxTarEntry(TarEntryType.SymbolicLink, "bin/pwn")
                {
                    LinkName = "../../../../Windows/win.ini",
                };
                tar.WriteEntry(sym);
            }

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await ArchiveService.InstallPackageAsync(
                    maliciousTar,
                    Path.Combine(tempDir.FullName, "out"),
                    "evil",
                    "1.0.0",
                    null,
                    null));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public async Task ExtractZipWithLimitsAndInstallPackageEnforceLimitsAndRollback()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-f2-");
        try
        {
            var manyZip = Path.Combine(tempDir.FullName, "many.zip");
            using (var fs = File.Create(manyZip))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                for (var i = 0; i < 4; i++)
                {
                    var e = zip.CreateEntry($"f{i}.txt");
                    using var es = e.Open();
                    es.Write("hello"u8);
                }
            }

            Assert.Throws<InvalidDataException>(() =>
                ArchiveService.ExtractZipWithLimits(
                    manyZip,
                    Path.Combine(tempDir.FullName, "ex-many"),
                    maxEntries: 2,
                    maxTotalBytes: 1024 * 1024,
                    maxSingleFileBytes: 1024 * 1024,
                    maxCompressionRatio: 100.0,
                    CancellationToken.None));

            Assert.Throws<InvalidDataException>(() =>
                ArchiveService.ExtractZipWithLimits(
                    manyZip,
                    Path.Combine(tempDir.FullName, "ex-single"),
                    maxEntries: 100,
                    maxTotalBytes: 1024 * 1024,
                    maxSingleFileBytes: 3,
                    maxCompressionRatio: 100.0,
                    CancellationToken.None));

            Assert.Throws<InvalidDataException>(() =>
                ArchiveService.ExtractZipWithLimits(
                    manyZip,
                    Path.Combine(tempDir.FullName, "ex-total"),
                    maxEntries: 100,
                    maxTotalBytes: 8,
                    maxSingleFileBytes: 1024 * 1024,
                    maxCompressionRatio: 100.0,
                    CancellationToken.None));

            // Prepare existing installation directory and verify failed update leaves it untouched.
            var baseDir = Path.Combine(tempDir.FullName, "apps");
            var targetDir = Path.Combine(baseDir, "node", "24.0.0");
            Directory.CreateDirectory(targetDir);
            var existingMarker = Path.Combine(targetDir, "node.exe");
            File.WriteAllText(existingMarker, "ORIGINAL-BINARY");

            var emptyZip = Path.Combine(tempDir.FullName, "empty-archive.zip");
            using (var fs = File.Create(emptyZip))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                zip.CreateEntry("empty_dir/");
            }

            await Assert.ThrowsAsync<InvalidDataException>(async () =>
                await ArchiveService.InstallPackageAsync(emptyZip, baseDir, "node", "24.0.0", null, null));

            Assert.True(File.Exists(existingMarker));
            Assert.Equal("ORIGINAL-BINARY", File.ReadAllText(existingMarker));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public async Task InstallPackageFailsCleanlyWithoutSplittingExistingDirWhenFileIsLocked()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempDir = Directory.CreateTempSubdirectory("unidevui-lock-");
        try
        {
            var baseDir = Path.Combine(tempDir.FullName, "apps");
            var targetDir = Path.Combine(baseDir, "node", "24.0.0");
            Directory.CreateDirectory(targetDir);
            var lockedExe = Path.Combine(targetDir, "node.exe");
            var siblingFile = Path.Combine(targetDir, "README.txt");
            File.WriteAllText(lockedExe, "LOCKED-V1");
            File.WriteAllText(siblingFile, "SIBLING-V1");

            var newZip = Path.Combine(tempDir.FullName, "node-v24-new.zip");
            using (var fs = File.Create(newZip))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var e = zip.CreateEntry("node/node.exe");
                using var es = e.Open();
                es.Write("NEW-V2"u8);
            }

            // Kunci file di folder instalasi lama agar rename atomik gagal bersih
            using (var lockStream = new FileStream(lockedExe, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                await Assert.ThrowsAsync<IOException>(async () =>
                    await ArchiveService.InstallPackageAsync(newZip, baseDir, "node", "24.0.0", null, null));
            }

            // Pastikan seluruh folder instalasi lama tetap utuh di lokasi semula
            Assert.True(File.Exists(lockedExe));
            Assert.True(File.Exists(siblingFile));
            Assert.Equal("LOCKED-V1", File.ReadAllText(lockedExe));
            Assert.Equal("SIBLING-V1", File.ReadAllText(siblingFile));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public void FindSevenZipBinaryIgnoresUntrustedPathExecutableAndPrefersTrustedDir()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-7zpath-");
        var prevPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            var untrustedDir = Path.Combine(tempDir.FullName, "untrusted_path");
            Directory.CreateDirectory(untrustedDir);
            File.WriteAllText(Path.Combine(untrustedDir, "7z.exe"), "FAKE-UNTRUSTED");
            Environment.SetEnvironmentVariable("PATH", untrustedDir + ";" + (prevPath ?? string.Empty));

            var baseDir = Path.Combine(tempDir.FullName, "app_base");
            Directory.CreateDirectory(baseDir);

            // Must ignore untrusted 7z.exe on PATH when no trusted local or system binary exists
            var missing = ArchiveService.FindSevenZipBinary(baseDir, trustedSystemPaths: []);
            Assert.Equal(string.Empty, missing);

            // Must pick verified local runtime binary under <baseDir>\7zip\<ver>\7zr.exe
            var trusted7zDir = Path.Combine(baseDir, "7zip", "26.06");
            Directory.CreateDirectory(trusted7zDir);
            var trusted7zr = Path.Combine(trusted7zDir, "7zr.exe");
            File.WriteAllText(trusted7zr, "TRUSTED-7ZR");

            var resolved = ArchiveService.FindSevenZipBinary(baseDir, trustedSystemPaths: []);
            Assert.Equal(trusted7zr, resolved);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", prevPath);
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public void ValidateSevenZipListingOutputParsesAfterSeparatorAndChecksArchiveNamedEntry()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-7zlist-");
        try
        {
            var destDir = Path.Combine(tempDir.FullName, "extract");

            // Entry with the exact same name as archivePath must still be parsed and validated after ----------
            var safeListing = """
                7-Zip 26.06 (x64) : Copyright (c) 1999-2026

                Listing archive: C:\tmp\pkg.7z

                --
                Path = C:\tmp\pkg.7z
                Type = 7z

                ----------
                Path = pkg.7z
                Size = 1024

                Path = bin\app.exe
                Size = 2048
                """;
            ArchiveService.ValidateSevenZipListingOutput(safeListing, destDir);

            // Entry with archive-like name + traversal after separator must be rejected (not skipped!)
            var traversalListing = """
                Listing archive: pkg.7z
                Path = pkg.7z
                ----------
                Path = ..\evil.exe
                Size = 64
                """;
            Assert.Throws<InvalidOperationException>(() =>
                ArchiveService.ValidateSevenZipListingOutput(traversalListing, destDir));

            // Symlink escaping destDir must be rejected
            var symlinkEscapeListing = """
                ----------
                Path = bin\link.txt
                Size = 0
                Symbolic Link = ..\..\outside.txt
                """;
            Assert.Throws<InvalidOperationException>(() =>
                ArchiveService.ValidateSevenZipListingOutput(symlinkEscapeListing, destDir));

            // Oversized single entry must be rejected
            var oversizedListing = $"""
                ----------
                Path = huge.bin
                Size = {ArchiveService.MaxArchiveSingleFileBytes + 1}
                """;
            Assert.Throws<InvalidDataException>(() =>
                ArchiveService.ValidateSevenZipListingOutput(oversizedListing, destDir));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public void AtomicFileServiceFallbackHandlesReplaceFailureAndCleansTempFiles()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-atomic-");
        try
        {
            var target = Path.Combine(tempDir.FullName, "settings.json");
            File.WriteAllText(target, "{\"v\":1}");

            // Simulate File.Replace throwing IOException -> fallback to File.Move succeeds cleanly
            AtomicFileService.WriteAllTextAtomic(
                target,
                "{\"v\":2}",
                replaceAction: (_, _, _) => throw new IOException("Simulated replace lock"));

            Assert.Equal("{\"v\":2}", File.ReadAllText(target));
            Assert.Empty(Directory.GetFiles(tempDir.FullName, "*.tmp.*"));

            // Simulate unrecoverable failure inside replaceAction -> temp file is cleaned up and original preserved
            Assert.Throws<InvalidOperationException>(() =>
                AtomicFileService.WriteAllTextAtomic(
                    target,
                    "{\"v\":3}",
                    replaceAction: (_, _, _) => throw new InvalidOperationException("Simulated fatal error")));

            Assert.Equal("{\"v\":2}", File.ReadAllText(target));
            Assert.Empty(Directory.GetFiles(tempDir.FullName, "*.tmp.*"));
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }

    [Fact]
    public void SelectUpdateExeEntryRequiresSingleRootUniDevUIExe()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-upzip-");
        try
        {
            string MakeZip(string name, params string[] entries)
            {
                var p = Path.Combine(tempDir.FullName, name);
                using var fs = File.Create(p);
                using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
                foreach (var e in entries)
                {
                    var item = zip.CreateEntry(e);
                    using var s = item.Open();
                    s.Write("MZ"u8);
                }
                return p;
            }

            // Valid single root UniDevUI.exe
            using (var z = ZipFile.OpenRead(MakeZip("valid.zip", "UniDevUI.exe", "README.md", "LICENSE")))
            {
                var chosen = AppUpdaterService.SelectUpdateExeEntry(z);
                Assert.Equal("UniDevUI.exe", chosen.FullName);
            }

            // Missing UniDevUI.exe (only another .exe) -> rejected
            using (var z = ZipFile.OpenRead(MakeZip("wrong-exe.zip", "other.exe")))
            {
                Assert.Throws<InvalidDataException>(() => AppUpdaterService.SelectUpdateExeEntry(z));
            }

            // Multiple .exe entries -> rejected
            using (var z = ZipFile.OpenRead(MakeZip("multi-exe.zip", "UniDevUI.exe", "helper.exe")))
            {
                Assert.Throws<InvalidDataException>(() => AppUpdaterService.SelectUpdateExeEntry(z));
            }

            // Nested UniDevUI.exe in subfolder -> rejected
            using (var z = ZipFile.OpenRead(MakeZip("nested-exe.zip", "sub/UniDevUI.exe")))
            {
                Assert.Throws<InvalidDataException>(() => AppUpdaterService.SelectUpdateExeEntry(z));
            }
        }
        finally
        {
            ArchiveService.DeleteDirectoryRobust(tempDir.FullName);
        }
    }
}
