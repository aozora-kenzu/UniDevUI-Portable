using System.Text;
using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class PackageManagerHubTests
{
    [Fact]
    public void IgnoreKeyAndSplitIgnoreKeyRoundTrip()
    {
        Assert.Equal("Git.Git", PackageManagerHubService.IgnoreKey("winget", "Git.Git"));
        Assert.Equal("scoop:ripgrep", PackageManagerHubService.IgnoreKey("scoop", "ripgrep"));
        Assert.Equal("npm:@biomejs/biome", PackageManagerHubService.IgnoreKey("npm", "npm:@biomejs/biome"));

        Assert.Equal(("winget", "Git.Git"), PackageManagerHubService.SplitIgnoreKey("Git.Git", "winget"));
        Assert.Equal(("scoop", "ripgrep"), PackageManagerHubService.SplitIgnoreKey("scoop:ripgrep", null));
        Assert.Equal(("cargo", "bat"), PackageManagerHubService.SplitIgnoreKey("bat", "cargo"));
    }

    [Fact]
    public void IsCoreProtectedPackageProtectsBootstrapComponents()
    {
        Assert.True(PackageManagerHubService.IsCoreProtectedPackage("choco", "chocolatey"));
        Assert.True(PackageManagerHubService.IsCoreProtectedPackage("npm", "npm"));
        Assert.True(PackageManagerHubService.IsCoreProtectedPackage("pip", "pip"));
        Assert.True(PackageManagerHubService.IsCoreProtectedPackage("pip", "setuptools"));
        Assert.True(PackageManagerHubService.IsCoreProtectedPackage("pip", "wheel"));
        Assert.False(PackageManagerHubService.IsCoreProtectedPackage("pip", "httpie"));
        Assert.False(PackageManagerHubService.IsCoreProtectedPackage("scoop", "git"));
    }

    [Fact]
    public void FormatDisplayNameNormalizesIdentifiers()
    {
        Assert.Equal("Visual Studio Code", PackageManagerHubService.FormatDisplayName("vscode", "Visual Studio Code"));
        Assert.Equal("7zip", PackageManagerHubService.FormatDisplayName("main/7zip.install", ""));
        Assert.Equal("Ripgrep", PackageManagerHubService.FormatDisplayName("ripgrep", ""));
        Assert.Equal("Rust Analyzer", PackageManagerHubService.FormatDisplayName("rust-analyzer", ""));
        Assert.Equal("@biomejs/biome", PackageManagerHubService.FormatDisplayName("@biomejs/biome", "@biomejs/biome"));
    }

    [Fact]
    public void ScoopParsersHandleExportStatusSearchAndFastSearch()
    {
        var exportJson = """
            Updating Scoop...
            {
              "apps": [
                { "Name": "ripgrep", "Version": "14.1.0", "Source": "main" },
                { "Name": "fd", "Version": "10.1.0", "Source": "main" }
              ]
            }
            """;
        var exported = PackageManagerHubService.ParseScoopExport(exportJson);
        Assert.Equal(2, exported.Count);
        Assert.Equal("ripgrep", exported[0].Id);
        Assert.Equal("14.1.0", exported[0].Version);
        Assert.Equal("main", exported[0].Source);

        var statusRaw = """
            Name     Installed Version Latest Version Missing Dependencies Info
            ----     ----------------- -------------- -------------------- ----
            ripgrep  14.1.0            14.1.1
            fd       10.1.0            10.1.0
            """;
        var statusMap = PackageManagerHubService.ParseScoopStatus(statusRaw);
        Assert.Equal("14.1.1", Assert.Contains("ripgrep", statusMap));
        Assert.DoesNotContain("fd", statusMap);

        var searchRaw = """
            Name    Version Source Binaries
            ----    ------- ------ --------
            ripgrep 14.1.1  main   rg.exe
            """;
        var searchRows = PackageManagerHubService.ParseScoopSearch(searchRaw);
        var sr = Assert.Single(searchRows);
        Assert.Equal("ripgrep", sr.Id);
        Assert.Equal("14.1.1", sr.Version);
        Assert.Equal("main", sr.Source);

        var fastRaw = """
            Results from local buckets...

            'main' bucket:
                ripgrep (14.1.1) --> includes 'rg.exe'
                fzf (0.56.3)
            """;
        var fastRows = PackageManagerHubService.ParseScoopSearchFast(fastRaw);
        Assert.Equal(2, fastRows.Count);
        Assert.Equal("main", fastRows[0].Source);
        Assert.Equal("14.1.1", fastRows[0].Version);
        Assert.Equal("fzf", fastRows[1].Id);
        Assert.Equal("0.56.3", fastRows[1].Version);
    }

    [Fact]
    public void ChocolateyParsersRespectPipeFormatAndPinnedFlag()
    {
        var listRaw = """
            7zip.install|24.09
            git.install|2.47.0
            """;
        var installed = PackageManagerHubService.ParseChocoPipeList(listRaw);
        Assert.Equal(2, installed.Count);
        Assert.Equal("7zip.install", installed[0].Id);

        var outdatedRaw = """
            7zip.install|24.09|24.10|false
            git.install|2.47.0|2.48.0|true
            """;
        var outdated = PackageManagerHubService.ParseChocoOutdated(outdatedRaw);
        Assert.Equal("24.10", Assert.Contains("7zip.install", outdated));
        Assert.DoesNotContain("git.install", outdated); // pinned=true excluded
    }

    [Fact]
    public void JsPackageManagerParsersParseNpmPnpmAndBun()
    {
        var npmJson = """
            {
              "dependencies": {
                "typescript": { "version": "5.7.2" },
                "@biomejs/biome": { "version": "1.9.4" }
              }
            }
            """;
        var npmList = PackageManagerHubService.ParseNpmGlobalJson(npmJson);
        Assert.Equal(2, npmList.Count);
        Assert.Contains(npmList, x => x.Id == "typescript" && x.Version == "5.7.2");

        var npmOutdated = PackageManagerHubService.ParseNpmOutdatedJson("""
            {
              "typescript": { "current": "5.7.2", "wanted": "5.7.2", "latest": "5.8.0" }
            }
            """);
        Assert.Equal("5.8.0", npmOutdated["typescript"]);

        var pnpmList = PackageManagerHubService.ParsePnpmGlobalJson("""
            [
              {
                "dependencies": {
                  "tsx": { "version": "4.19.2" }
                }
              }
            ]
            """);
        var tsx = Assert.Single(pnpmList);
        Assert.Equal("tsx", tsx.Id);
        Assert.Equal("4.19.2", tsx.Version);

        var bunRaw = """
            C:\Users\dev\.bun\install\global node_modules
            ├── @biomejs/biome@1.9.4
            └── prettier@3.4.2
            """;
        var bunList = PackageManagerHubService.ParseBunGlobalList(bunRaw);
        Assert.Equal(2, bunList.Count);
        Assert.Equal("@biomejs/biome", bunList[0].Id);
        Assert.Equal("1.9.4", bunList[0].Version);
        Assert.Equal("prettier", bunList[1].Id);
        Assert.Equal("3.4.2", bunList[1].Version);
    }

    [Fact]
    public void PythonRustDotnetAndPSGalleryParsersWorkOffline()
    {
        var uvRaw = """
            ruff v0.8.2
            - ruff.exe
            black v24.10.0
            - black.exe
            """;
        var uvList = PackageManagerHubService.ParseUvToolList(uvRaw);
        Assert.Equal(2, uvList.Count);
        Assert.Equal("0.8.2", uvList[0].Version);
        Assert.Equal("24.10.0", uvList[1].Version);

        var pipList = PackageManagerHubService.ParsePipListJson("""
            [
              { "name": "httpie", "version": "3.2.3" },
              { "name": "rich", "version": "13.9.4" }
            ]
            """);
        Assert.Equal(2, pipList.Count);
        Assert.Equal("httpie", pipList[0].Id);

        var pipOut = PackageManagerHubService.ParsePipOutdatedJson("""
            [
              { "name": "httpie", "version": "3.2.3", "latest_version": "3.2.4" }
            ]
            """);
        Assert.Equal("3.2.4", pipOut["httpie"]);

        var cargoRaw = """
            bat v0.24.0:
                bat.exe
            eza v0.20.12:
                eza.exe
            """;
        var cargoList = PackageManagerHubService.ParseCargoInstallList(cargoRaw);
        Assert.Equal(2, cargoList.Count);
        Assert.Equal("0.24.0", cargoList[0].Version);

        var dotnetRaw = """
            Package Id      Version      Commands
            ---------------------------------------
            dotnet-ef       9.0.0        dotnet-ef
            """;
        var dotnetList = PackageManagerHubService.ParseDotnetToolList(dotnetRaw);
        var ef = Assert.Single(dotnetList);
        Assert.Equal("dotnet-ef", ef.Id);
        Assert.Equal("9.0.0", ef.Version);

        var psRaw = "Terminal-Icons\t0.11.0\tPSGallery\nposh-git\t1.1.0\t\n";
        var psList = PackageManagerHubService.ParsePSGalleryInstalled(psRaw);
        Assert.Equal(2, psList.Count);
        Assert.Equal("PSGallery", psList[1].Source);
    }

    [Fact]
    public void AnnotateInstalledAcrossManagersHonorsManagerPriorityAndUpdates()
    {
        var rows = new List<PackageEntry>
        {
            new() { Manager = "npm", Id = "typescript", Name = "typescript", Version = "5.8.0" },
            new() { Manager = "npm", Id = "eslint", Name = "eslint", Version = "9.17.0" },
        };
        var installed = new List<PackageEntry>
        {
            new() { Manager = "pnpm", Id = "typescript", Name = "typescript", Version = "5.6.0" },
            new() { Manager = "npm", Id = "typescript", Name = "typescript", Version = "5.7.0" },
        };

        var annotated = PackageManagerHubService.AnnotateInstalledAcrossManagers(rows, ["npm", "pnpm", "bun"], installed);

        Assert.True(annotated[0].Installed);
        Assert.Equal("npm", annotated[0].Manager); // npm prioritized ahead of pnpm
        Assert.Equal("5.7.0", annotated[0].InstalledVer);
        Assert.True(annotated[0].HasUpdate);
        Assert.Equal("5.8.0", annotated[0].AvailableVer);

        Assert.False(annotated[1].Installed);
    }

    [Fact]
    public void IconDatabaseServiceLoadsFromBytesAndResolvesLookupKeys()
    {
        var json = """
            {
              "icons_and_screenshots": {
                "Winget.Microsoft.VisualStudioCode": {
                  "icon": "https://example.com/vscode.png",
                  "images": ["https://example.com/shot1.png"]
                },
                "Scoop.ripgrep": {
                  "icon": "https://example.com/rg.png",
                  "images": []
                }
              }
            }
            """;

        var svc = new IconDatabaseService();
        svc.LoadFromBytes(Encoding.UTF8.GetBytes(json));

        Assert.Equal(2, svc.EntryCount);

        var keys = IconDatabaseService.GenerateIconLookupKeys("winget", "Microsoft.VisualStudioCode", "VS Code");
        Assert.Contains("Winget.Microsoft.VisualStudioCode", keys);

        var hitExact = svc.Lookup("winget", "Microsoft.VisualStudioCode", "VS Code");
        Assert.Equal("https://example.com/vscode.png", hitExact.Icon);
        Assert.Single(hitExact.Screenshots);

        var hitCaseInsensitive = svc.Lookup("scoop", "RIPGREP", "Ripgrep");
        Assert.Equal("https://example.com/rg.png", hitCaseInsensitive.Icon);

        var miss = svc.Lookup("npm", "nonexistent-pkg", "Missing");
        Assert.Equal(string.Empty, miss.Icon);
        Assert.Empty(miss.Screenshots);
    }

    [Fact]
    public void BuildMonogramAndComputeCacheFileNameHandleVariantsCleanly()
    {
        Assert.Equal("VS", IconDatabaseService.BuildMonogram("Visual Studio Code", "Microsoft.VisualStudioCode"));
        Assert.Equal("7Z", IconDatabaseService.BuildMonogram("7-Zip", "7zip.7zip"));
        Assert.Equal("BB", IconDatabaseService.BuildMonogram("@biomejs/biome", ""));
        Assert.Equal("RI", IconDatabaseService.BuildMonogram("ripgrep", ""));
        Assert.Equal("GG", IconDatabaseService.BuildMonogram("", "Git.Git"));
        Assert.Equal("?", IconDatabaseService.BuildMonogram("---", null));

        var hashA = IconDatabaseService.ComputeCacheFileName("https://example.com/icon.png");
        var hashB = IconDatabaseService.ComputeCacheFileName("https://example.com/icon.png");
        var hashC = IconDatabaseService.ComputeCacheFileName("//example.com/icon.png");
        Assert.Equal(hashA, hashB);
        Assert.Equal(hashA, hashC);
        Assert.EndsWith(".img", hashA);
        Assert.Equal(28, hashA.Length); // 24 hex chars + ".img"

        Assert.Equal(string.Empty, IconDatabaseService.ComputeCacheFileName("ftp://example.com/icon.png"));
        Assert.Equal(string.Empty, IconDatabaseService.ComputeCacheFileName("not-a-url"));
    }

    [Fact]
    public void ResolveTheSvgSlugCandidatesExcludesDashBrowserAndPrefersDarkSvg()
    {
        var firefoxSlugs = IconDatabaseService.ResolveTheSvgSlugCandidates("winget", "Mozilla.Firefox", "Firefox Browser");
        Assert.Contains("firefox", firefoxSlugs);
        Assert.DoesNotContain(firefoxSlugs, s => s.Contains("-browser", StringComparison.OrdinalIgnoreCase));

        var braveSlugs = IconDatabaseService.ResolveTheSvgSlugCandidates("winget", "Brave.Brave", "Brave Browser");
        Assert.Contains("brave", braveSlugs);
        Assert.DoesNotContain(braveSlugs, s => s.Contains("-browser", StringComparison.OrdinalIgnoreCase));

        var nodeSlugs = IconDatabaseService.ResolveTheSvgSlugCandidates("runtime", "node", "Node.js (LTS)");
        Assert.Contains("nodejs", nodeSlugs);

        var pipSlugs = IconDatabaseService.ResolveTheSvgSlugCandidates("pkgmgr", "pip", "pip");
        Assert.Contains("pypi", pipSlugs);

        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-thesvg-");
        try
        {
            var firefoxDir = Path.Combine(tempDir.FullName, "firefox");
            var firefoxBrowserDir = Path.Combine(tempDir.FullName, "firefox-browser");
            Directory.CreateDirectory(firefoxDir);
            Directory.CreateDirectory(firefoxBrowserDir);

            var darkPath = Path.Combine(firefoxDir, "dark.svg");
            var defaultPath = Path.Combine(firefoxDir, "default.svg");
            File.WriteAllText(darkPath, "<svg/>");
            File.WriteAllText(defaultPath, "<svg/>");
            File.WriteAllText(Path.Combine(firefoxBrowserDir, "default.svg"), "<svg/>");

            var found = IconDatabaseService.FindTheSvgIconPath(tempDir.FullName, "winget", "Mozilla.Firefox", "Firefox Browser");
            Assert.Equal(darkPath, found);

            File.Delete(darkPath);
            var fallback = IconDatabaseService.FindTheSvgIconPath(tempDir.FullName, "winget", "Mozilla.Firefox", "Firefox Browser");
            Assert.Equal(defaultPath, fallback);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void NormalizeSvgForDarkThemeRecolorsMonochromeDarkSvgAndPreservesMultiColor()
    {
        var darkMono = """<svg viewBox="0 0 24 24"><path fill="#000000" d="M0 0h24v24z"/></svg>""";
        var recolored = IconDatabaseService.NormalizeSvgForDarkTheme(darkMono);
        Assert.Contains("#E6EAF0", recolored, StringComparison.OrdinalIgnoreCase);

        var currentColorSvg = """<svg viewBox="0 0 24 24"><path fill="currentColor" stroke="#111" d="M0 0h24v24z"/></svg>""";
        var recoloredCurrent = IconDatabaseService.NormalizeSvgForDarkTheme(currentColorSvg);
        Assert.DoesNotContain("currentColor", recoloredCurrent);
        Assert.Contains("#E6EAF0", recoloredCurrent, StringComparison.OrdinalIgnoreCase);

        var multiColor = """<svg viewBox="0 0 24 24"><path fill="#FF6600" d="M0 0h12v12z"/><path fill="#1E1E1E" d="M12 12h12v12z"/></svg>""";
        var preserved = IconDatabaseService.NormalizeSvgForDarkTheme(multiColor);
        Assert.Contains("#FF6600", preserved, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void IconifyHelpersPrioritizeShortNamesAndMatchExpandedBrandSets()
    {
        Assert.Equal("google-chrome", IconDatabaseService.SanitizeIconCacheSlug("  Google_Chrome!! "));
        Assert.Equal("stirling-pdf", IconDatabaseService.SanitizeIconCacheSlug("Stirling PDF"));
        Assert.Equal(string.Empty, IconDatabaseService.SanitizeIconCacheSlug("../../../"));

        var denoQueries = IconDatabaseService.ResolveIconifyQueryCandidates("winget", "DenoLand.Deno", "Deno");
        Assert.Equal("deno", denoQueries[0]);

        var claudeQueries = IconDatabaseService.ResolveIconifyQueryCandidates("winget", "Anthropic.Claude", "Claude");
        Assert.Equal("claude", claudeQueries[0]);

        var opencodeQueries = IconDatabaseService.ResolveIconifyQueryCandidates("npm", "@opencode/cli", "@opencode/cli");
        Assert.Equal("opencode", opencodeQueries[0]);

        var stirlingQueries = IconDatabaseService.ResolveIconifyQueryCandidates("winget", "StirlingTools.StirlingPDF", "Stirling-PDF");
        Assert.Contains("stirling-pdf", stirlingQueries);

        var laragonQueries = IconDatabaseService.ResolveIconifyQueryCandidates("winget", "LeNgocKhoa.Laragon", "Laragon 6.0.0");
        Assert.Equal("laragon", laragonQueries[0]);

        var navicatQueries = IconDatabaseService.ResolveIconifyQueryCandidates("winget", "PremiumSoft.NavicatPremium", "PremiumSoft Navicat Premium 17.2");
        Assert.Contains("navicat", navicatQueries);

        var host = IconDatabaseService.IconifyApiHosts[0];
        Assert.Equal("https://icons.botsec.dev", host);
        var searchUrl = IconDatabaseService.BuildIconifySearchUrl(host + "/", "deno");
        Assert.Equal($"{host}/search?query=deno&limit=32", searchUrl);

        var logosSearchUrl = IconDatabaseService.BuildIconifySearchUrl(host + "/", "deno", 32, "Logos");
        Assert.Equal($"{host}/search?query=deno&limit=32&category=Logos", logosSearchUrl);

        var directNames = IconDatabaseService.BuildIconifyDirectLookupNames(stirlingQueries);
        Assert.Contains("stirling-pdf", directNames);
        var batchUrl = IconDatabaseService.BuildIconifyBatchJsonUrl(host + "/", "selfhst", directNames);
        Assert.StartsWith($"{host}/selfhst.json?icons=", batchUrl);
        Assert.Contains("stirling-pdf", batchUrl);

        var batchJson = """{"prefix":"selfhst","icons":{"stirling-pdf":{"body":"<path/>"}},"not_found":["stirlingpdf"]}""";
        Assert.Equal("stirling-pdf", IconDatabaseService.TrySelectMatchFromBatchJson(batchJson, directNames));

        var svgUrl = IconDatabaseService.BuildIconifySvgUrl(host + "/", "thesvg-color", "deno");
        Assert.Equal($"{host}/thesvg-color/deno.svg", svgUrl);
        Assert.DoesNotContain("height=", svgUrl);

        var emSvg = """<svg xmlns="http://www.w3.org/2000/svg" width="1em" height="1em" viewBox="0 0 24 24"><path fill="#0e83cd" d="M0 0h24v24z"/></svg>""";
        var normalizedEmSvg = IconDatabaseService.NormalizeSvgForDarkTheme(emSvg);
        Assert.DoesNotContain("1em", normalizedEmSvg);
        Assert.Contains("width=\"24\"", normalizedEmSvg);
        Assert.Contains("height=\"24\"", normalizedEmSvg);

        var json = """{"icons":["simple-icons:claude","logos:claude-icon","thesvg-color:claude-color","thesvg-color:claude-browser"]}""";
        var best = IconDatabaseService.TrySelectBestIconifyMatch(json, claudeQueries);
        Assert.NotNull(best);
        Assert.Equal(("thesvg-color", "claude-color"), best!.Value);

        var monoJson = """{"icons":["hugeicons:claude","thesvg:claude","simple-icons:claude"]}""";
        var monoBest = IconDatabaseService.TrySelectBestIconifyMatch(monoJson, claudeQueries);
        Assert.NotNull(monoBest);
        Assert.Equal(("thesvg", "claude"), monoBest!.Value);

        var fallbackSetJson = """{"icons":["hugeicons:claude","ri:claude-fill"]}""";
        var fallbackSetBest = IconDatabaseService.TrySelectBestIconifyMatch(fallbackSetJson, claudeQueries);
        Assert.NotNull(fallbackSetBest);
        Assert.Equal(("hugeicons", "claude"), fallbackSetBest!.Value);

        var colorOnlyJson = """{"icons":["logos:claude-ai","thesvg-color:claude-color"]}""";
        var colorBest = IconDatabaseService.TrySelectBestIconifyMatch(colorOnlyJson, claudeQueries);
        Assert.NotNull(colorBest);
        Assert.Equal(("thesvg-color", "claude-color"), colorBest!.Value);

        var vscodeJson = """{"icons":["vscode-icons:file-type-deno","arcticons:other-app"]}""";
        var vscodeBest = IconDatabaseService.TrySelectBestIconifyMatch(vscodeJson, denoQueries);
        Assert.NotNull(vscodeBest);
        Assert.Equal(("vscode-icons", "file-type-deno"), vscodeBest!.Value);

        var unrelatedJson = """{"icons":["thesvg-color:something-else"]}""";
        Assert.Null(IconDatabaseService.TrySelectBestIconifyMatch(unrelatedJson, denoQueries));

        var portableDir = IconDatabaseService.DefaultPortableSvgDir(@"C:\Apps\UniDevUI\");
        Assert.Equal(@"C:\Apps\UniDevUI\data\icons", portableDir);

        var portableDbPath = IconDatabaseService.DefaultCachePath(@"C:\Apps\UniDevUI\");
        Assert.Equal(@"C:\Apps\UniDevUI\data\icon_database_v2.json", portableDbPath);

        // CamelCase Winget ID prioritizes hyphenated slug so cache aligns with display name
        Assert.Equal("stirling-pdf", stirlingQueries[0]);

        // ARP\, MSIX\, Store 9... IDs should resolve to clean product slugs without publisher hijack
        var arpFirefox = IconDatabaseService.ResolveIconifyQueryCandidates("winget", @"ARP\Machine\X64\Mozilla Firefox", "Mozilla Firefox (x64 en-US)");
        Assert.Equal("firefox", arpFirefox[0]);

        var storeFirefox = IconDatabaseService.ResolveIconifyQueryCandidates("winget", "9NZVDKPMR9RD", "Mozilla Firefox");
        Assert.Equal("firefox", storeFirefox[0]);

        var msixThunderbird = IconDatabaseService.ResolveIconifyQueryCandidates(
            "winget",
            @"MSIX\MozillaThunderbird.MozillaThunderbirdRelease_162.0.0.0_x64__h5892qc0xkpca",
            "Mozilla Thunderbird");
        Assert.Equal("thunderbird", msixThunderbird[0]);

        var storeThunderbird = IconDatabaseService.ResolveIconifyQueryCandidates("winget", "9MX7TGVGQFCL", "Mozilla Thunderbird");
        Assert.Equal("thunderbird", storeThunderbird[0]);

        // Google Favicon Grabber helper: accepts real product domains, rejects blocklisted registries/hosts
        Assert.Equal(
            "https://www.google.com/s2/favicons?domain=navicat.com&sz=64",
            IconDatabaseService.BuildGoogleFaviconUrl("https://www.navicat.com/en/products"));
        Assert.Equal(string.Empty, IconDatabaseService.BuildGoogleFaviconUrl("https://github.com/org/repo"));
        Assert.Equal(string.Empty, IconDatabaseService.BuildGoogleFaviconUrl("https://www.npmjs.com/package/foo"));
        Assert.Equal(string.Empty, IconDatabaseService.BuildGoogleFaviconUrl("https://pypi.org/project/bar"));
        Assert.Equal(string.Empty, IconDatabaseService.BuildGoogleFaviconUrl("http://localhost:3000"));
    }

    [Fact]
    public void ParseScoopSearchIgnoresWarnNoMatchesDiagnosticLines()
    {
        var fastEmpty = """
            WARN  No matches found.
            """;
        Assert.Empty(PackageManagerHubService.ParseScoopSearchFast(fastEmpty));

        var fastMixed = """
            WARN  Skipping stale bucket
            'extras' bucket:
                firefox (136.0)
            """;
        var parsedFast = PackageManagerHubService.ParseScoopSearchFast(fastMixed);
        var entry = Assert.Single(parsedFast);
        Assert.Equal("firefox", entry.Id);
        Assert.Equal("136.0", entry.Version);
        Assert.Equal("extras", entry.Source);

        var tableWithWarn = """
            Name    Version Source Binaries
            ----    ------- ------ --------
            WARN    No      matches found.
            ripgrep 14.1.1  main   rg.exe
            """;
        var parsedTable = PackageManagerHubService.ParseScoopSearch(tableWithWarn);
        var rg = Assert.Single(parsedTable);
        Assert.Equal("ripgrep", rg.Id);
    }

    [Fact]
    public void ComputeSearchRelevanceScorePrioritizesExactAndPrefixMatches()
    {
        var exact = PackageManagerHubService.ComputeSearchRelevanceScore("git", "Git", "Distributed VCS", "winget", true, "git");
        var prefix = PackageManagerHubService.ComputeSearchRelevanceScore("Git.Git", "GitHub CLI", "Work with GitHub", "winget", false, "git");
        var descOnly = PackageManagerHubService.ComputeSearchRelevanceScore("Acme.Tool", "Acme Tool", "Includes git plugin", "scoop", false, "git");

        Assert.True(exact > prefix);
        Assert.True(prefix > descOnly);
    }

    [Fact]
    public void WingetSettingsServiceInspectAndTogglePreservesOtherSettings()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-winget-cfg-");
        try
        {
            var settingsPath = Path.Combine(tempDir.FullName, "settings.json");
            File.WriteAllText(settingsPath, """
                {
                  // comment allowed
                  "visual": { "progressBar": "rainbow" },
                }
                """);

            var before = WingetSettingsService.InspectStatus(settingsPath);
            Assert.True(before.Exists);
            Assert.False(before.IsAccelerated);

            var enabled = WingetSettingsService.SetDownloadAccelerator(true, settingsPath);
            Assert.True(enabled.IsAccelerated);
            Assert.Equal("wininet", enabled.Downloader);

            var written = File.ReadAllText(settingsPath);
            Assert.Contains("rainbow", written);
            Assert.Contains("wininet", written);

            var disabled = WingetSettingsService.SetDownloadAccelerator(false, settingsPath);
            Assert.False(disabled.IsAccelerated);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void AppUpdaterServiceParsesReleaseAndComparesSemanticVersions()
    {
        Assert.True(AppUpdaterService.CompareAppVersions("2.0.0", "2.1.0") < 0);
        Assert.True(AppUpdaterService.CompareAppVersions("2.0.0-alpha", "2.0.0") < 0);
        Assert.Equal(0, AppUpdaterService.CompareAppVersions("v2.1.0", "2.1.0"));
        Assert.True(AppUpdaterService.CompareAppVersions("2.2.0", "2.1.0") > 0);

        var releaseJson = """
            {
              "tag_name": "v2.1.0",
              "html_url": "https://github.com/aozora-kenzu/UniDevUI-Portable/releases/tag/v2.1.0",
              "body": "Performance & queue update",
              "assets": [
                {
                  "name": "UniDevUI-win-x64.zip",
                  "browser_download_url": "https://github.com/aozora-kenzu/UniDevUI-Portable/releases/download/v2.1.0/UniDevUI-win-x64.zip",
                  "size": 31457280
                },
                {
                  "name": "UniDevUI.exe",
                  "browser_download_url": "https://github.com/aozora-kenzu/UniDevUI-Portable/releases/download/v2.1.0/UniDevUI.exe",
                  "size": 25000000
                }
              ]
            }
            """;

        var info = AppUpdaterService.ParseReleaseJson(releaseJson, "2.0.0", "12:00:00");
        Assert.True(info.UpdateAvailable);
        Assert.Equal("2.1.0", info.LatestVersion);
        Assert.Equal("UniDevUI.exe", info.AssetName);
        Assert.Equal("12:00:00", info.CheckedAtText);
    }

    [Fact]
    public void NormalizeSvgForDarkThemeConvertsAlphaMaskFillToWhiteAndResolvesAntigravity()
    {
        var slugsById = IconDatabaseService.ResolveTheSvgSlugCandidates("winget", "Google.Antigravity", "Antigravity");
        Assert.Contains("google-antigravity", slugsById);

        var slugsByName = IconDatabaseService.ResolveTheSvgSlugCandidates("winget", "", "Antigravity");
        Assert.Contains("google-antigravity", slugsByName);

        var figmaAlphaSvg = """
            <svg viewBox="0 0 16 15" fill="none">
              <mask id="m" style="mask-type:alpha" maskUnits="userSpaceOnUse">
                <path d="M0 0h16v15z" fill="black"/>
              </mask>
              <g mask="url(#m)">
                <path d="M0 0h8v8z" fill="#FFE432"/>
                <path d="M8 0h8v8z" fill="#FC413D"/>
                <path d="M0 8h16v7z" fill="#3186FF"/>
              </g>
            </svg>
            """;

        var normalized = IconDatabaseService.NormalizeSvgForDarkTheme(figmaAlphaSvg);
        Assert.Contains("fill=\"#FFFFFF\"", normalized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#FFE432", normalized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#FC413D", normalized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#3186FF", normalized, StringComparison.OrdinalIgnoreCase);

        var monoWithMask = """
            <svg viewBox="0 0 24 24">
              <mask id="m2" style="mask-type:alpha">
                <rect width="24" height="24" fill="#000"/>
              </mask>
              <g mask="url(#m2)">
                <path d="M0 0h24v24z" fill="#000000"/>
              </g>
            </svg>
            """;
        var normalizedMono = IconDatabaseService.NormalizeSvgForDarkTheme(monoWithMask);
        Assert.Contains("fill=\"#FFFFFF\"", normalizedMono, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#E6EAF0", normalizedMono, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ScoopResolvesToScoopSlugAndSettingsDelayAndNotificationEscapeWork()
    {
        var scoopSlugs = IconDatabaseService.ResolveTheSvgSlugCandidates("pkgmgr", "scoop", "Scoop");
        Assert.Equal("scoop", scoopSlugs[0]);
        Assert.DoesNotContain("powershell", scoopSlugs);

        var settingsMin = new AppSettings { AutoCheckIntervalMinutes = 45, AutoCheckIntervalHours = 6 };
        Assert.Equal(45, settingsMin.EffectiveAutoCheckMinutes());

        var settingsFallbackHours = new AppSettings { AutoCheckIntervalMinutes = -1, AutoCheckIntervalHours = 4 };
        Assert.Equal(240, settingsFallbackHours.EffectiveAutoCheckMinutes());

        var settingsOff = new AppSettings { AutoCheckIntervalMinutes = 0 };
        Assert.Equal(0, settingsOff.EffectiveAutoCheckMinutes());

        var ps = WindowsNotificationService.BuildToastPowerShellScript("UniDevUI <v2>", "5 updates & 1 critical");
        Assert.Contains("ToastNotificationManager", ps);
        Assert.Contains("FromBase64String", ps);
        var escaped = WindowsNotificationService.EscapeXml("A & B <v2>");
        Assert.Equal("A &amp; B &lt;v2&gt;", escaped);

        var loc = new LocalizationService();
        loc.SetLanguage("en");
        Assert.Equal("Check Update", loc.BtnCheckUpdate);
        Assert.Equal("Show UniDevUI", loc.TrayShowApp);
        Assert.Equal("Check Updates", loc.TrayCheckLts);
        Assert.Contains("3 update(s) available", loc.FormatTrayUpdatesTooltip(3));

        loc.SetLanguage("id");
        Assert.Equal("Cek Update", loc.BtnCheckUpdate);
        Assert.Equal("Tampilkan UniDevUI", loc.TrayShowApp);
        Assert.Equal("Cek Update", loc.TrayCheckLts);
        Assert.Equal("Keluar UniDevUI", loc.TrayQuitApp);
        Assert.Contains("3 pembaruan tersedia", loc.FormatTrayUpdatesTooltip(3));

        var chkContent = """
            aaaaaaaaaaaaaaaabbbbbbbbbbbbbbbbccccccccccccccccdddddddddddddddd  UniDevUI.exe
            1111111111111111222222222222222233333333333333334444444444444444  UniDevUI-v2.0.1-win-x64.zip
            """;
        var parsedHash = AppUpdaterService.ParseSha256FromChecksumFile(chkContent, "UniDevUI-v2.0.1-win-x64.zip");
        Assert.Equal("1111111111111111222222222222222233333333333333334444444444444444", parsedHash);
        Assert.Equal(string.Empty, AppUpdaterService.ParseSha256FromChecksumFile(chkContent, "other.exe"));

        var parsedRelease = AppUpdaterService.ParseReleaseJson("""
            {
              "tag_name": "v2.0.2",
              "html_url": "https://github.com/aozora-kenzu/UniDevUI-Portable/releases/tag/v2.0.2",
              "assets": [
                {
                  "name": "UniDevUI.exe",
                  "browser_download_url": "https://example.com/UniDevUI.exe",
                  "size": 40500000,
                  "digest": "sha256:abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789"
                },
                {
                  "name": "SHA256SUMS.txt",
                  "browser_download_url": "https://example.com/SHA256SUMS.txt",
                  "size": 175
                }
              ]
            }
            """, "2.0.1", "12:00:00");
        Assert.True(parsedRelease.UpdateAvailable);
        Assert.Equal("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", parsedRelease.ExpectedSha256);

        // Pastikan script self-updater memakai Copy-Item (bukan Move-Item) pada $stagedExe dan -LiteralPath di semua Test-Path
        var updateScript = AppUpdaterService.BuildUpdateApplyScript(
            1234,
            @"D:\Tools\[Portable]\UniDevUI.exe",
            @"D:\Tools\[Portable]\UniDevUI.exe.new",
            @"D:\Tools\[Portable]\UniDevUI.exe.bak",
            @"D:\Tools\[Portable]",
            @"C:\Temp\apply.ps1");
        Assert.Contains("Copy-Item -LiteralPath $stagedExe -Destination $currentExe -Force", updateScript);
        Assert.DoesNotContain("Move-Item -LiteralPath $stagedExe", updateScript);
        Assert.DoesNotContain("Test-Path $", updateScript);
        Assert.Contains("Test-Path -LiteralPath $backupExe", updateScript);
        Assert.Contains("Test-Path -LiteralPath $currentExe", updateScript);
        Assert.Contains("Test-Path -LiteralPath $stagedExe", updateScript);
        Assert.Equal("https://example.com/SHA256SUMS.txt", parsedRelease.ChecksumAssetUrl);
    }

    [Fact]
    public void IsSafePackageIdValidatesScopedScoopAndRejectsInjection()
    {
        Assert.True(PackageManagerHubService.IsSafePackageId("npm", "@biomejs/biome"));
        Assert.True(PackageManagerHubService.IsSafePackageId("pnpm", "typescript"));
        Assert.True(PackageManagerHubService.IsSafePackageId("bun", "@types/node"));
        Assert.True(PackageManagerHubService.IsSafePackageId("scoop", "extras/vscode"));
        Assert.True(PackageManagerHubService.IsSafePackageId("pip", "httpie"));
        Assert.True(PackageManagerHubService.IsSafePackageId("psgallery", "Terminal-Icons"));

        Assert.False(PackageManagerHubService.IsSafePackageId("npm", "-flag-injection"));
        Assert.False(PackageManagerHubService.IsSafePackageId("npm", "pkg && calc.exe"));
        Assert.False(PackageManagerHubService.IsSafePackageId("scoop", "../../evil"));
        Assert.False(PackageManagerHubService.IsSafePackageId("pip", "pkg;whoami"));
        Assert.False(PackageManagerHubService.IsSafePackageId("psgallery", "PSReadLine' ; calc"));
        Assert.False(PackageManagerHubService.IsSafePackageId("choco", ""));
    }
}
