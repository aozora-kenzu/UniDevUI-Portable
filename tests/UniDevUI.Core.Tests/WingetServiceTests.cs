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

    [Fact]
    public void IsWindowsBuiltInAppSeparatesInboxWindowsAppsFromUserApps()
    {
        Assert.True(WingetService.IsWindowsBuiltInApp("winget", @"MSIX\Microsoft.WindowsCalculator_11.2607.0.0_x64__8wekyb3d8bbwe", "Windows Calculator"));
        Assert.True(WingetService.IsWindowsBuiltInApp("winget", @"MSIX\MicrosoftWindows.Client.WebExperience_526.28801.60.0_x64__cw5n1h2txyewy", "Windows Web Experience Pack"));
        Assert.True(WingetService.IsWindowsBuiltInApp("winget", "Microsoft.Edge", "Microsoft Edge"));
        Assert.True(WingetService.IsWindowsBuiltInApp("winget", "Microsoft.WindowsTerminal", "Windows Terminal"));
        Assert.True(WingetService.IsWindowsBuiltInApp("winget", "9PCFS5B6T72H", "Paint"));
        Assert.True(WingetService.IsWindowsBuiltInApp("winget", "9NBLGGH5FV99", "Paint 3D"));

        // Third-party apps starting with "Paint " must remain in User Apps (no false positive)
        Assert.False(WingetService.IsWindowsBuiltInApp("winget", "Systemax.PaintToolSAI", "Paint Tool SAI"));
        Assert.False(WingetService.IsWindowsBuiltInApp("winget", "Corel.PaintShopPro", "Paint Shop Pro"));

        Assert.False(WingetService.IsWindowsBuiltInApp("winget", "Microsoft.VisualStudioCode", "Visual Studio Code"));
        Assert.False(WingetService.IsWindowsBuiltInApp("winget", "Microsoft.PowerShell", "PowerShell 7"));
        Assert.False(WingetService.IsWindowsBuiltInApp("winget", @"MSIX\MozillaThunderbird.MozillaThunderbirdRelease_162.0.0.0_x64__h5892qc0xkpca", "Mozilla Thunderbird"));
        Assert.False(WingetService.IsWindowsBuiltInApp("winget", @"ARP\Machine\X64\Mozilla Firefox", "Mozilla Firefox (x64 en-US)"));
        Assert.False(WingetService.IsWindowsBuiltInApp("npm", "typescript", "typescript"));
    }

    [Fact]
    public void SystemIconLocatorParsesDisplayIconSpecsAndResolvesMsixAssets()
    {
        var parsedQuoted = SystemIconLocator.ParseDisplayIconSpec("\"C:\\Program Files\\Mozilla Firefox\\firefox.exe\",0");
        Assert.NotNull(parsedQuoted);
        Assert.Equal(@"C:\Program Files\Mozilla Firefox\firefox.exe", parsedQuoted!.FilePath);
        Assert.Equal(0, parsedQuoted.IconIndex);
        Assert.False(parsedQuoted.IsImageFile);

        var parsedIndexed = SystemIconLocator.ParseDisplayIconSpec(@"C:\Apps\MyApp\app.dll,-101");
        Assert.NotNull(parsedIndexed);
        Assert.Equal(@"C:\Apps\MyApp\app.dll", parsedIndexed!.FilePath);
        Assert.Equal(-101, parsedIndexed.IconIndex);

        // Generic system binaries must be rejected
        Assert.Null(SystemIconLocator.ParseDisplayIconSpec(@"C:\Windows\System32\msiexec.exe,0"));
        Assert.Null(SystemIconLocator.ParseDisplayIconSpec(@"C:\Windows\System32\shell32.dll,2"));

        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-msix-");
        try
        {
            var assetsDir = Path.Combine(tempDir.FullName, "Assets");
            Directory.CreateDirectory(assetsDir);

            File.WriteAllText(Path.Combine(tempDir.FullName, "AppxManifest.xml"), """
                <?xml version="1.0" encoding="utf-8"?>
                <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                         xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
                  <Applications>
                    <Application Id="App">
                      <uap:VisualElements Square44x44Logo="Assets\Square44x44Logo.png" />
                    </Application>
                  </Applications>
                </Package>
                """);

            var contrastPath = Path.Combine(assetsDir, "Square44x44Logo.targetsize-48_contrast-black.png");
            var unplated48 = Path.Combine(assetsDir, "Square44x44Logo.targetsize-48_altform-unplated.png");
            var scale100 = Path.Combine(assetsDir, "Square44x44Logo.scale-100.png");
            File.WriteAllBytes(contrastPath, [1, 2, 3]);
            File.WriteAllBytes(unplated48, [1, 2, 3]);
            File.WriteAllBytes(scale100, [1, 2, 3]);

            var resolved = SystemIconLocator.ResolveMsixLogoPath(tempDir.FullName);
            Assert.NotNull(resolved);
            Assert.Equal(unplated48, resolved!.FilePath);
            Assert.True(resolved.IsImageFile);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ConPtyChunkExtractorFlushesVtProgressFramesWithoutCrLfAndThrottlesUpdates()
    {
        // Simulasi output ConPTY Windows 11 yang menggambar ulang progress bar lewat VT sequence tanpa CR/LF
        var pending = new System.Text.StringBuilder();
        pending.Append("\x1b[5;1H███  15.0 MB / 396 MB\x1b[K");

        var ready1 = ConPtyRunner.ExtractReadyConsoleChunk(pending);
        Assert.Equal(0, pending.Length);
        var frames1 = ConPtyRunner.SplitConsoleFrames(ready1);
        Assert.Single(frames1);
        var (dl1, tot1, pct1, ok1) = ConPtyRunner.ParseWingetProgressLine(frames1[0]);
        Assert.True(ok1);
        Assert.True(dl1 > 0 && tot1 > dl1 && pct1 > 0);

        // Simulasi frame kedua dengan VT cursor positioning di awal dan teks tanpa trailing \x1b[K
        pending.Append("\x1b[5;1H███  20.0 MB / 396 MB");
        _ = ConPtyRunner.ExtractReadyConsoleChunk(pending);
        Assert.Contains("20.0 MB / 396 MB", pending.ToString());

        // Saat frame berikutnya masuk, frame sebelumnya langsung ter-flush tanpa menumpuk
        pending.Append("\x1b[5;1H███  45.0 MB / 396 MB\x1b[K");
        var ready2 = ConPtyRunner.ExtractReadyConsoleChunk(pending);
        Assert.Equal(0, pending.Length);
        var frames2 = ConPtyRunner.SplitConsoleFrames(ready2);
        Assert.Equal(2, frames2.Count);

        // Simulasi output sangat panjang tanpa CR/LF/VT break tidak boleh memotong ESC sequence di ekor
        pending.Append(new string('A', 4200) + "\x1b[5;");
        var ready3 = ConPtyRunner.ExtractReadyConsoleChunk(pending);
        Assert.Equal(4200, ready3.Length);
        Assert.Equal("\x1b[5;", pending.ToString());

        // Verifikasi throttle progres 150 ms: frame pertama dan selesai selalu lewat, jeda < 150 ms ditahan
        Assert.True(ConPtyRunner.ShouldEmitThrottledProgress(nowSec: 0.05, lastPushSec: -1, percent: 5, downloaded: 50, total: 1000));
        Assert.False(ConPtyRunner.ShouldEmitThrottledProgress(nowSec: 0.12, lastPushSec: 0.05, percent: 10, downloaded: 100, total: 1000));
        Assert.True(ConPtyRunner.ShouldEmitThrottledProgress(nowSec: 0.21, lastPushSec: 0.05, percent: 20, downloaded: 200, total: 1000));
        Assert.True(ConPtyRunner.ShouldEmitThrottledProgress(nowSec: 0.22, lastPushSec: 0.21, percent: 100, downloaded: 1000, total: 1000));
    }

    [Fact]
    public void IsWingetUnknownVersionErrorDetects0x8A15002B()
    {
        Assert.True(WingetService.IsWingetUnknownVersionError(new WingetExitException(-1978335189, "winget exited with code -1978335189 (0x8A15002B)")));
        Assert.True(WingetService.IsWingetUnknownVersionError(new InvalidOperationException("failed with 0x8a15002b")));
        Assert.False(WingetService.IsWingetUnknownVersionError(new WingetExitException(-1978335212, "0x8A150014")));
    }

    [Fact]
    public void EnrichUnknownVersionsFromRegistryResolvesSublimeTextAndSuppressesFalseUpdates()
    {
        // Case 1: Sublime Text 4 build 4215 installed, Winget reports Unknown -> Available 4.0.0.421500 (already latest!)
        var upToDateRow = new WingetTableRow
        {
            Name = "Sublime Text",
            Id = "SublimeHQ.SublimeText.4",
            Version = "Unknown",
            Available = "4.0.0.421500",
            Source = "winget",
        };
        // Case 2: Sublime Text 4 build 4215 installed, newer build 4.0.0.421600 available (real update!)
        var outdatedRow = new WingetTableRow
        {
            Name = "Sublime Text",
            Id = "SublimeHQ.SublimeText.4",
            Version = "Unknown",
            Available = "4.0.0.421600",
            Source = "winget",
        };
        // Case 3: Unmatched app with Unknown version must still clear literal "Unknown"
        var unresolvableRow = new WingetTableRow
        {
            Name = "Mystery App",
            Id = "Vendor.MysteryApp",
            Version = "Unknown",
            Available = "2.0.0",
            Source = "winget",
        };

        var regApps = new List<RegistryAppEntry>
        {
            new("Sublime Text", string.Empty, "Sublime HQ Pty Ltd", "Sublime Text_is1", string.Empty, @"C:\Program Files\Sublime Text\"),
        };

        IEnumerable<string> FakeEnumExes(string dir) =>
            string.Equals(dir.TrimEnd('\\'), @"C:\Program Files\Sublime Text", StringComparison.OrdinalIgnoreCase)
                ?
                [
                    @"C:\Program Files\Sublime Text\crash_handler.exe",
                    @"C:\Program Files\Sublime Text\plugin_host-3.14.exe",
                    @"C:\Program Files\Sublime Text\subl.exe",
                    @"C:\Program Files\Sublime Text\sublime_text.exe",
                    @"C:\Program Files\Sublime Text\unins000.exe",
                    @"C:\Program Files\Sublime Text\update_installer.exe",
                ]
                : [];

        string? FakeReadVersion(string path) => Path.GetFileName(path).ToLowerInvariant() switch
        {
            "sublime_text.exe" => "4215",
            "unins000.exe" => "51.1054.0.0",
            _ => string.Empty,
        };

        WingetService.EnrichUnknownVersionsFromRegistry(
            [upToDateRow, outdatedRow, unresolvableRow],
            regApps,
            fileVersionReader: FakeReadVersion,
            fileExists: _ => false,
            directoryExeEnumerator: FakeEnumExes);

        // Up-to-date Sublime Text resolves real version and clears false update
        Assert.Equal("4.0.0.421500", upToDateRow.Version);
        Assert.Equal(string.Empty, upToDateRow.Available);

        // Outdated Sublime Text resolves real version and preserves real update
        Assert.Equal("4.0.0.421500", outdatedRow.Version);
        Assert.Equal("4.0.0.421600", outdatedRow.Available);

        // Unresolvable app clears literal "Unknown" so UI never renders "vUnknown"
        Assert.Equal(string.Empty, unresolvableRow.Version);
        Assert.Equal("2.0.0", unresolvableRow.Available);
    }

    [Fact]
    public void MsStoreUnknownVersionIsCleanedInShowAndSearchAnnotation()
    {
        var showSample = """
            Found GitHub Copilot CLI [XPDC8MMRVCF73P]
            Version: Unknown
            Publisher: GitHub, Inc
            License: http://gh.io/terms
            Installer:
              Installer Type: msstore
            """;

        var det = WingetService.ParseWingetShowOutput(showSample, "XPDC8MMRVCF73P", "msstore");
        Assert.True(det.Loaded);
        Assert.Equal(string.Empty, det.Version);
        Assert.Equal("msstore", det.Source);

        var searchRows = new List<WingetTableRow>
        {
            new()
            {
                Name = "GitHub Copilot CLI",
                Id = "XPDC8MMRVCF73P",
                Version = "Unknown",
                Source = "msstore",
            },
        };
        var annotated = WingetService.AnnotateSearchRowsInstalled(
            searchRows,
            new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase),
            [],
            [],
            new Dictionary<string, IgnoredApp>(StringComparer.OrdinalIgnoreCase));

        var row = Assert.Single(annotated);
        Assert.Equal(string.Empty, row.Version);
    }

    [Fact]
    public async Task ConPtyRunnerEnforcesShortTimeoutAndTerminatesChild()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            await Assert.ThrowsAsync<TimeoutException>(async () =>
                await ConPtyRunner.RunWithConPtyAsync(
                    "TimeoutTest",
                    0,
                    null,
                    null,
                    "powershell.exe",
                    ["-NoProfile", "-Command", "Start-Sleep -Seconds 30"],
                    CancellationToken.None,
                    timeout: TimeSpan.FromMilliseconds(700)));
        }
        catch (ConPtyLaunchException)
        {
            // Headless environments without ConPTY support cannot launch pseudo-consoles.
        }
    }
}
