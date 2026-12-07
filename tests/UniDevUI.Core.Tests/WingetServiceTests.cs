using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class WingetServiceTests
{
    [Fact]
    public void SplitConsoleFramesHandlesCrLfAndAnsiSequences()
    {
        var input = "\x1b[32mDownloading\r\n\x1b[0m  10 MB / 40 MB\r20 MB / 40 MB\nDone!\n";
        var frames = ConPtyRunner.SplitConsoleFrames(input);

        Assert.Equal(["Downloading", "10 MB / 40 MB", "20 MB / 40 MB", "Done!"], frames);
    }

    [Fact]
    public void ParseWingetProgressLineExtractsBytesPercentAndRejectsNoise()
    {
        var (dl, tot, pct, ok) = ConPtyRunner.ParseWingetProgressLine("  ██████████░░░░░  12.5 MB / 50.0 MB");
        Assert.True(ok);
        Assert.True(dl > 0);
        Assert.Equal(dl * 4, tot);
        Assert.InRange(pct, 24.5, 25.5);

        var (dlPct, totPct, pctOnly, okPct) = ConPtyRunner.ParseWingetProgressLine("████ 75%");
        Assert.True(okPct);
        Assert.Equal(0, dlPct);
        Assert.Equal(0, totPct);
        Assert.Equal(75.0, pctOnly, 1);

        var (_, _, _, notOk) = ConPtyRunner.ParseWingetProgressLine("Successfully verified installer hash");
        Assert.False(notOk);
    }

    [Fact]
    public void IsMeaningfulWingetLineFiltersSpinnersAndBars()
    {
        Assert.False(ConPtyRunner.IsMeaningfulWingetLine(""));
        Assert.False(ConPtyRunner.IsMeaningfulWingetLine("-"));
        Assert.False(ConPtyRunner.IsMeaningfulWingetLine(@"\"));
        Assert.False(ConPtyRunner.IsMeaningfulWingetLine("|"));
        Assert.False(ConPtyRunner.IsMeaningfulWingetLine("/"));
        Assert.False(ConPtyRunner.IsMeaningfulWingetLine("█████████████"));
        Assert.True(ConPtyRunner.IsMeaningfulWingetLine("Starting package install..."));
    }

    [Fact]
    public void ParseWingetTableParsesColumnsAndEllipsisIds()
    {
        var sample = """
            Name                        Id                               Version   Available Source
            ---------------------------------------------------------------------------------------
            7-Zip 24.09 (x64)           7zip.7zip                        24.09     24.10     winget
            Microsoft Visual Studio Co… Microsoft.VisualStudioCode       1.95.0              winget
            Git                         Git.Git                          2.47.0    2.48.0    winget
            """;

        var rows = WingetService.ParseWingetTable(sample);

        Assert.Equal(3, rows.Count);
        Assert.Equal("7zip.7zip", rows[0].Id);
        Assert.Equal("24.09", rows[0].Version);
        Assert.Equal("24.10", rows[0].Available);
        Assert.Equal("winget", rows[0].Source);

        Assert.Equal("Microsoft.VisualStudioCode", rows[1].Id);
        Assert.Equal("1.95.0", rows[1].Version);
        Assert.Equal(string.Empty, rows[1].Available);

        Assert.Equal("Git.Git", rows[2].Id);
        Assert.Equal("2.48.0", rows[2].Available);
    }

    [Fact]
    public void ParseWingetShowOutputParsesMetadataAndTags()
    {
        var sample = """
            Found Git [Git.Git]
            Version: 2.47.1
            Publisher: The Git Development Community
            Author: Linus Torvalds & Git Contributors
            Description:
              Git is a free and open source distributed version control system.
              Fast and reliable.
            Homepage: https://git-scm.com/
            License: GPL-2.0
            Tags:
              git
              vcs
              cli
            Installer:
              Installer Type: inno
              Installer Url: https://github.com/git-for-windows/git/releases/download/v2.47.1/Git-2.47.1-64-bit.exe
              Installer SHA256: abcdef123456
            """;

        var det = WingetService.ParseWingetShowOutput(sample, "Git.Git", "winget");

        Assert.True(det.Loaded);
        Assert.Equal("Git", det.Name);
        Assert.Equal("Git.Git", det.Id);
        Assert.Equal("2.47.1", det.Version);
        Assert.Equal("The Git Development Community", det.Publisher);
        Assert.Contains("distributed version control", det.Description);
        Assert.Equal("https://git-scm.com/", det.Homepage);
        Assert.Equal("GPL-2.0", det.License);
        Assert.Equal("inno", det.InstallerType);
        Assert.Contains("git", det.Tags);
        Assert.Contains("vcs", det.Tags);
    }

    [Fact]
    public void MatchInstalledEssentialMatchesByExactIdAndRegistryAlias()
    {
        var gitRow = new WingetTableRow
        {
            Name = "Git",
            Id = "Git.Git",
            Version = "2.47.0",
            Available = "2.48.0",
            Source = "winget",
        };
        var byId = new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase)
        {
            ["Git.Git"] = gitRow,
        };
        var regApps = new List<RegistryAppEntry>
        {
            new("7-Zip 24.09 (x64 edition)", "24.09", "Igor Pavlov"),
        };

        var gitApp = new EssentialApp { Id = "git", Name = "Git", WingetId = "Git.Git" };
        var gitMatch = WingetService.MatchInstalledEssential(gitApp, byId, regApps, [gitRow]);
        Assert.True(gitMatch.Installed);
        Assert.True(gitMatch.ExactWinget);
        Assert.Equal("2.47.0", gitMatch.InstalledVer);
        Assert.Equal("2.48.0", gitMatch.AvailableVer);

        var sevenZipApp = new EssentialApp { Id = "7zip", Name = "7-Zip", WingetId = "7zip.7zip" };
        var zipMatch = WingetService.MatchInstalledEssential(sevenZipApp, byId, regApps, [gitRow]);
        Assert.True(zipMatch.Installed);
        Assert.False(zipMatch.ExactWinget);
        Assert.Equal("24.09", zipMatch.InstalledVer);
        Assert.Equal("registry", zipMatch.MatchedVia);
    }

    [Fact]
    public void AnnotateSearchRowsInstalledRespectsIgnoredPolicies()
    {
        var installed = new WingetTableRow
        {
            Name = "Git",
            Id = "Git.Git",
            Version = "2.47.0",
            Available = "2.48.0",
            Source = "winget",
        };
        var powerToys = new WingetTableRow
        {
            Name = "PowerToys",
            Id = "Microsoft.PowerToys",
            Version = "0.86.0",
            Available = "0.87.0",
            Source = "winget",
        };
        var byId = new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase)
        {
            ["Git.Git"] = installed,
            ["Microsoft.PowerToys"] = powerToys,
        };
        var searchRows = new List<WingetTableRow>
        {
            new() { Name = "Git", Id = "Git.Git", Version = "2.48.0", Source = "winget" },
            new() { Name = "PowerToys", Id = "Microsoft.PowerToys", Version = "0.87.0", Source = "winget" },
        };
        var ignored = new Dictionary<string, IgnoredApp>(StringComparer.OrdinalIgnoreCase)
        {
            ["Git.Git"] = new IgnoredApp { Id = "Git.Git", SkippedVersion = "2.48.0" },
        };

        var annotated = WingetService.AnnotateSearchRowsInstalled(searchRows, byId, [], [installed, powerToys], ignored);

        Assert.True(annotated[0].Installed);
        Assert.False(annotated[0].HasUpdate); // suppressed by skip_version = 2.48.0

        Assert.True(annotated[1].Installed);
        Assert.True(annotated[1].HasUpdate);
        Assert.Equal("0.87.0", annotated[1].Available);
    }

    [Fact]
    public void IsManageableWingetIdRejectsArpMsixAndTruncated()
    {
        Assert.True(WingetService.IsManageableWingetId("Microsoft.VisualStudioCode"));
        Assert.False(WingetService.IsManageableWingetId(@"ARP\Machine\X64\{1234}"));
        Assert.False(WingetService.IsManageableWingetId(@"MSIX\Microsoft.WindowsTerminal_1.21"));
        Assert.False(WingetService.IsManageableWingetId("   "));
        Assert.False(WingetService.IsManageableWingetId(""));
    }

    [Fact]
    public void AppendCustomAppAppendsAndDeduplicatesInEssentialsConf()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-ess-");
        try
        {
            var confPath = EssentialsConfigService.EnsureConfig(tempDir.FullName);

            var custom = new EssentialApp
            {
                Id = "custom_jq",
                Name = "jq CLI",
                Category = "dev",
                WingetId = "jqlang.jq",
                Source = "winget",
                Description = "Command-line JSON processor",
            };

            Assert.True(EssentialsConfigService.AppendCustomApp(confPath, custom));
            Assert.False(EssentialsConfigService.AppendCustomApp(confPath, custom)); // duplicate winget_id ignored

            var (apps, warnings) = EssentialsConfigService.ParseFile(confPath);
            Assert.Empty(warnings);
            var parsed = Assert.Single(apps, a => a.WingetId == "jqlang.jq");
            Assert.Equal("jq CLI", parsed.Name);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ParseWingetTableSupportsLocalizedHeadersAndRejectsUnrecognizedShowErrors()
    {
        var germanSample = """
            Name                        ID                     Version   Verfügbar   Quelle
            -----------------------------------------------------------------------------------
            Git                         Git.Git                2.47.0    2.48.0      winget
            7-Zip 24.09 (x64)           7zip.7zip              24.09                 winget
            """;

        var rows = WingetService.ParseWingetTable(germanSample);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Git.Git", rows[0].Id);
        Assert.Equal("2.48.0", rows[0].Available);
        Assert.Equal("winget", rows[0].Source);
        Assert.Equal("7zip.7zip", rows[1].Id);
        Assert.Equal(string.Empty, rows[1].Available);
        Assert.Equal("winget", rows[1].Source);

        var errorShow = """
            Error: Package matching input criteria was not found
            Detail: Source winget unreachable
            """;
        var det = WingetService.ParseWingetShowOutput(errorShow, "Foo.Bar", "winget");
        Assert.False(det.Loaded);
    }
}
