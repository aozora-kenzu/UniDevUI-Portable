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
}
