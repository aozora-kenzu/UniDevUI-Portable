using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class ToolsAndSizeTests
{
    [Fact]
    public void BinaryProbeExtractVersionHandlesVariousFormats()
    {
        Assert.Equal("24.22.3", BinaryProbeService.ExtractVersionString("node", "v24.22.3\r\n"));
        Assert.Equal("1.27.4", BinaryProbeService.ExtractVersionString("go", "go version go1.27.4 windows/amd64"));
        Assert.Equal("8.5.13", BinaryProbeService.ExtractVersionString("php", "PHP 8.5.13 (cli) (built: Nov 2026)"));
        Assert.Equal("26.06", BinaryProbeService.ExtractVersionString("7zip", "7-Zip (r) 26.06 (x64) : Copyright (c) 1999-2026"));
        Assert.Equal(string.Empty, BinaryProbeService.ExtractVersionString("node", ""));
    }

    [Fact]
    public void ToolsServiceParsersAndStatusComputationWork()
    {
        Assert.Equal("2.7.0", ToolsService.NormalizeToolVersion("v2.7.0+abcdef"));
        Assert.Equal("0.5.1", ToolsService.ParseScoopVersion("Current Scoop version:\nv0.5.1 - Released at 2026-01-01"));

        var (ver, url) = ToolsService.ParseWingetShowVersionAndUrl("""
            Found Microsoft Edge WebView2 Runtime [Microsoft.EdgeWebView2Runtime]
            Version: 144.0.3719.92
            Publisher: Microsoft Corporation
            Installer Url: https://msedge.sf.dl.delivery.mp.microsoft.com/filestreamingservice/files/installer.exe
            """);
        Assert.Equal("144.0.3719.92", ver);
        Assert.StartsWith("https://", url);

        Assert.Equal("not_installed", ToolsService.ComputeToolStatus(false, "1.0.0", "1.0.0"));
        Assert.Equal("uptodate", ToolsService.ComputeToolStatus(true, "1.2.3", "1.2.3"));
        Assert.Equal("outdated", ToolsService.ComputeToolStatus(true, "1.2.2", "1.2.3"));
        Assert.Equal("ahead", ToolsService.ComputeToolStatus(true, "1.3.0", "1.2.3"));
        Assert.Equal("unknown", ToolsService.ComputeToolStatus(true, "", "1.2.3"));
    }

    [Fact]
    public void SizeProbeHelpersParseHeadersFormatBytesAndPersistCache()
    {
        Assert.Equal(12345678L, SizeProbeService.ParseContentRangeTotal("bytes 0-0/12345678"));
        Assert.Equal(0L, SizeProbeService.ParseContentRangeTotal("bytes 0-0/*"));
        Assert.Equal("512 B", SizeProbeService.FormatBytes(512));
        Assert.Equal("1.5 MB", SizeProbeService.FormatBytes(1572864));

        var tempDir = Directory.CreateTempSubdirectory("unidevui-sizecache-");
        try
        {
            var cachePath = Path.Combine(tempDir.FullName, "size_cache.json");
            var input = new Dictionary<string, long>
            {
                ["https://example.com/a.zip"] = 1048576,
                ["https://example.com/zero.zip"] = 0,
            };
            SizeProbeService.SaveSizeCache(cachePath, input);

            var loaded = SizeProbeService.LoadSizeCache(cachePath);
            Assert.Single(loaded);
            Assert.Equal(1048576L, loaded["https://example.com/a.zip"]);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ClassifyStderrLogLevelDistinguishesBenignProgressWarningsAndErrors()
    {
        // Benign progress/info emitted on stderr by Go, Cargo, Git, Rustup, npm
        Assert.Equal("STDOUT", ToolsService.ClassifyStderrLogLevel("go: downloading github.com/containerd/console v1.0.3"));
        Assert.Equal("STDOUT", ToolsService.ClassifyStderrLogLevel("go: downloading github.com/pkg/errors v0.9.1"));
        Assert.Equal("STDOUT", ToolsService.ClassifyStderrLogLevel("   Compiling thiserror v2.0.0"));
        Assert.Equal("STDOUT", ToolsService.ClassifyStderrLogLevel("Downloading crates ..."));
        Assert.Equal("STDOUT", ToolsService.ClassifyStderrLogLevel("Cloning into 'repo'..."));
        Assert.Equal("STDOUT", ToolsService.ClassifyStderrLogLevel("npm notice New minor version of npm available!"));
        Assert.Equal("STDOUT", ToolsService.ClassifyStderrLogLevel("info: downloading component 'cargo'"));

        // Warnings emitted on stderr
        Assert.Equal("WARN", ToolsService.ClassifyStderrLogLevel("npm WARN deprecated rimraf@3.0.2"));
        Assert.Equal("WARN", ToolsService.ClassifyStderrLogLevel("\x1b[33mwarning:\x1b[0m unused variable `x`"));
        Assert.Equal("WARN", ToolsService.ClassifyStderrLogLevel("WARN  Skipping stale bucket"));

        // True errors emitted on stderr
        Assert.Equal("ERROR", ToolsService.ClassifyStderrLogLevel("\x1b[31merror[E0425]:\x1b[0m cannot find value `x`"));
        Assert.Equal("ERROR", ToolsService.ClassifyStderrLogLevel("npm ERR! code ECONNREFUSED"));
        Assert.Equal("ERROR", ToolsService.ClassifyStderrLogLevel("fatal: not a git repository (or any of the parent directories): .git"));
        Assert.Equal("ERROR", ToolsService.ClassifyStderrLogLevel("go: cannot find main module"));
        Assert.Equal("ERROR", ToolsService.ClassifyStderrLogLevel("Failed to download package metadata"));
        // Error dan warning yang diawali kata kerja progres (Installing/Downloading/Updating) tidak boleh lolos sebagai STDOUT
        Assert.Equal("ERROR", ToolsService.ClassifyStderrLogLevel("Installing package foo failed: access is denied"));
        Assert.Equal("ERROR", ToolsService.ClassifyStderrLogLevel("Downloading package archive: could not resolve host"));
        Assert.Equal("ERROR", ToolsService.ClassifyStderrLogLevel("Updating index error: ECONNREFUSED"));
        Assert.Equal("WARN", ToolsService.ClassifyStderrLogLevel("Downloading package warning: deprecated mirror"));
    }

    [Fact]
    public void BuildCmdBatchArgumentsSafelyQuotesSpacesAndRejectsControlChars()
    {
        var cmdArgs = ToolsService.BuildCmdBatchArguments(
            @"C:\Program Files\nodejs\npm.cmd",
            ["install", "-g", "my pkg", @"--prefix=C:\My Tools\npm"]);

        Assert.StartsWith("/d /s /c \"\"C:\\Program Files\\nodejs\\npm.cmd\"", cmdArgs);
        Assert.EndsWith("\"", cmdArgs);
        Assert.Contains("\"my pkg\"", cmdArgs);
        Assert.Contains("\"--prefix=C:\\My Tools\\npm\"", cmdArgs);

        Assert.Throws<ArgumentException>(() =>
            ToolsService.BuildCmdBatchArguments("npm.cmd\r\necho pwn", ["install"]));
        Assert.Throws<ArgumentException>(() =>
            ToolsService.BuildCmdBatchArguments("npm.cmd", ["install", "foo\nbar"]));
    }

    [Fact]
    public void VsBuildToolsSpecAndVsWhereParserSeparate2022And2026WithRecommendedOnly()
    {
        var spec2026 = ToolsService.ResolveVsBuildToolsSpec("2026");
        Assert.Equal("2026", spec2026.Variant);
        Assert.Equal("Microsoft.VisualStudio.BuildTools", spec2026.WingetId);
        Assert.Equal("https://aka.ms/vs/stable/vs_buildtools.exe", spec2026.BootstrapUrl);
        Assert.Contains("--add Microsoft.VisualStudio.Workload.VCTools", spec2026.OverrideArgs);
        Assert.Contains("--includeRecommended", spec2026.OverrideArgs);
        Assert.DoesNotContain("--all", spec2026.OverrideArgs);

        var specDefault = ToolsService.ResolveVsBuildToolsSpec(null);
        Assert.Equal("2026", specDefault.Variant);

        var spec2022 = ToolsService.ResolveVsBuildToolsSpec("2022");
        Assert.Equal("2022", spec2022.Variant);
        Assert.Equal("Microsoft.VisualStudio.2022.BuildTools", spec2022.WingetId);
        Assert.Equal("https://aka.ms/vs/17/release/vs_BuildTools.exe", spec2022.BootstrapUrl);
        Assert.Contains("--add Microsoft.VisualStudio.Workload.VCTools", spec2022.OverrideArgs);
        Assert.Contains("--includeRecommended", spec2022.OverrideArgs);

        var vswhereJson = """
            [
              {
                "displayName": "Visual Studio Build Tools 2022",
                "productId": "Microsoft.VisualStudio.Product.BuildTools",
                "installationPath": "C:\\Program Files (x86)\\Microsoft Visual Studio\\2022\\BuildTools",
                "installationVersion": "17.14.36109.1",
                "catalog": { "productDisplayVersion": "17.14.2" }
              },
              {
                "displayName": "Visual Studio Build Tools 2026",
                "productId": "Microsoft.VisualStudio.Product.BuildTools",
                "installationPath": "C:\\Program Files (x86)\\Microsoft Visual Studio\\18\\BuildTools",
                "installationVersion": "18.12.1.0",
                "catalog": { "productDisplayVersion": "18.12.1" }
              }
            ]
            """;

        var parsed = ToolsService.ParseVsWhereJson(vswhereJson);
        Assert.Equal(2, parsed.Count);

        var match2022 = ToolsService.MatchVsWhereForVariant(parsed, "2022");
        Assert.NotNull(match2022);
        Assert.StartsWith("17.", match2022!.InstallationVersion);

        var match2026 = ToolsService.MatchVsWhereForVariant(parsed, "2026");
        Assert.NotNull(match2026);
        Assert.StartsWith("18.", match2026!.InstallationVersion);
    }

    [Fact]
    public void CargoBinstallAndInstallArgBuildersRespectJobsAndMode()
    {
        var binstallInstall = ToolsService.BuildCargoBinstallArgs("tauri-cli", "install");
        Assert.Equal(["--no-confirm", "--disable-strategies", "compile", "tauri-cli"], binstallInstall);

        var binstallUpdate = ToolsService.BuildCargoBinstallArgs("tauri-cli", "update");
        Assert.Equal(["--no-confirm", "--disable-strategies", "compile", "--force", "tauri-cli"], binstallUpdate);

        var cargoAuto = ToolsService.BuildCargoInstallArgs("tauri-cli", "update", buildJobs: 0, forceOnUpdate: false);
        Assert.Equal(["install", "tauri-cli"], cargoAuto);

        var cargoLimited = ToolsService.BuildCargoInstallArgs("tauri-cli", "update", buildJobs: 2, forceOnUpdate: true);
        Assert.Equal(["install", "tauri-cli", "--jobs", "2", "--force"], cargoLimited);

        var cargoFix = ToolsService.BuildCargoInstallArgs("ripgrep", "fix", buildJobs: 99, forceOnUpdate: false);
        Assert.Equal(["install", "ripgrep", "--jobs", "64", "--force"], cargoFix);
    }
}
