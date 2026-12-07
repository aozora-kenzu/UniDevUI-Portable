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
}
