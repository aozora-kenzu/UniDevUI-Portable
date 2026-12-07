using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class PackagesConfigServiceTests
{
    [Fact]
    public void DefaultPackagesConfParsesAll13BuiltinPackages()
    {
        var (packages, warnings) = PackagesConfigService.ParseString(PackagesConfigService.DefaultPackagesConf());

        Assert.Empty(warnings);
        Assert.Equal(13, packages.Count);
        Assert.Equal(8, packages.Count(p => p.Category == "core"));
        Assert.Equal(5, packages.Count(p => p.Category == "stack"));
        Assert.All(packages, p => Assert.NotEmpty(p.Versions));
    }

    [Fact]
    public void SyncMissingDefaultsAppendsMissingBlocksWithoutOverwritingEdits()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-pkg-");
        try
        {
            var path = PackagesConfigService.ConfigPath(tempDir.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """
                # User comment
                [node]
                name = Custom Node Label
                category = core
                version 22.0.0 = https://nodejs.org/dist/v22.0.0/node-v22.0.0-win-x64.zip
                """);

            var added = PackagesConfigService.SyncMissingDefaults(path);
            Assert.Equal(12, added.Count);

            var (pkgs, _) = PackagesConfigService.ParseFile(path);
            Assert.Equal(13, pkgs.Count);
            Assert.Equal("Custom Node Label", pkgs.First(p => p.Id == "node").Name);
            Assert.Contains("# User comment", File.ReadAllText(path));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void UpdateVersionsInFileReplacesVersionsPreservingCommentsAndOtherSections()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-upd-");
        try
        {
            var path = PackagesConfigService.ConfigPath(tempDir.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """
                # Top comment
                [node]
                name = Node.js (LTS)
                category = core
                version 22.0.0 = https://nodejs.org/dist/v22.0.0/node-v22.0.0-win-x64.zip
                version 20.0.0 = https://nodejs.org/dist/v20.0.0/node-v20.0.0-win-x64.zip

                [custom_tool]
                name = Custom Tool
                version 1.0.0 = https://example.com/custom-1.0.0.zip
                """);

            var updates = new Dictionary<string, List<VersionEntry>>
            {
                ["NODE"] =
                [
                    new VersionEntry("24.22.3", "https://nodejs.org/dist/v24.22.3/node-v24.22.3-win-x64.zip"),
                    new VersionEntry("22.23.5", "https://nodejs.org/dist/v22.23.5/node-v22.23.5-win-x64.zip"),
                ],
            };

            PackagesConfigService.UpdateVersionsInFile(path, updates);

            var updatedRaw = File.ReadAllText(path);
            Assert.Contains("# Top comment", updatedRaw);
            Assert.Contains("name = Node.js (LTS)", updatedRaw);
            Assert.Contains("https://example.com/custom-1.0.0.zip", updatedRaw);

            var (pkgs, warnings) = PackagesConfigService.ParseFile(path);
            Assert.Empty(warnings);
            var node = pkgs.First(p => p.Id == "node");
            Assert.Equal(2, node.Versions.Count);
            Assert.Equal("24.22.3", node.Versions[0].Version);
            Assert.Equal("22.23.5", node.Versions[1].Version);
            Assert.Equal("1.0.0", pkgs.First(p => p.Id == "custom_tool").Versions[0].Version);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void SettingsServicePersistsWindowMaximizeAndClampsBounds()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-set-");
        try
        {
            var settingsPath = Path.Combine(tempDir.FullName, "settings.json");
            var input = SettingsService.DefaultSettings();
            input.WindowMaximized = true;
            input.WindowWidth = 1440;
            input.WindowHeight = 900;
            SettingsService.Save(input, settingsPath);

            var loaded = SettingsService.Load(settingsPath);
            Assert.True(loaded.WindowMaximized);
            Assert.Equal(1440, loaded.WindowWidth);
            Assert.Equal(900, loaded.WindowHeight);

            var clamped = SettingsService.Normalize(new AppSettings
            {
                WindowMaximized = false,
                WindowWidth = 400,
                WindowHeight = 200,
            });
            Assert.False(clamped.WindowMaximized);
            Assert.Equal(1000, clamped.WindowWidth);
            Assert.Equal(620, clamped.WindowHeight);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ParseAndUpdateVersionsIgnoreAndPreserveNonVersionUrlKeys()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-h5-");
        try
        {
            var path = PackagesConfigService.ConfigPath(tempDir.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """
                [node]
                name = Node.js
                homepage = https://nodejs.org
                win-x64 = https://example.com/should-not-be-version.zip
                version 22.0.0 = https://nodejs.org/dist/v22.0.0/node-v22.0.0-win-x64.zip
                """);

            var (pkgs, warnings) = PackagesConfigService.ParseFile(path);
            var node = Assert.Single(pkgs);
            var ver = Assert.Single(node.Versions);
            Assert.Equal("22.0.0", ver.Version);
            Assert.Contains(warnings, w => w.Contains("homepage", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(warnings, w => w.Contains("win-x64", StringComparison.OrdinalIgnoreCase));

            PackagesConfigService.UpdateVersionsInFile(path, new Dictionary<string, List<VersionEntry>>
            {
                ["node"] = [new VersionEntry("24.0.0", "https://nodejs.org/dist/v24.0.0/node-v24.0.0-win-x64.zip")],
            });

            var updatedRaw = File.ReadAllText(path);
            Assert.Contains("homepage = https://nodejs.org", updatedRaw);
            Assert.Contains("win-x64 = https://example.com/should-not-be-version.zip", updatedRaw);
            Assert.Contains("version 24.0.0 = https://nodejs.org/dist/v24.0.0/node-v24.0.0-win-x64.zip", updatedRaw);
            Assert.DoesNotContain("22.0.0", updatedRaw);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
