using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class EssentialsConfigServiceTests
{
    [Fact]
    public void DefaultEssentialsConfParsesAll27CuratedApps()
    {
        var (apps, warnings) = EssentialsConfigService.ParseString(EssentialsConfigService.DefaultEssentialsConf());

        Assert.Empty(warnings);
        Assert.Equal(27, apps.Count);
        var laragon = apps.Single(a => a.Id == "laragon");
        Assert.Equal(["latest", "6.0.0"], laragon.Versions);
        Assert.Contains(apps, a => a.Source == "msstore" && a.WingetId == "9NKSQGP7F2NH");
    }

    [Fact]
    public void SyncMissingDefaultsPreservesCustomEntries()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-ess-");
        try
        {
            var path = EssentialsConfigService.ConfigPath(tempDir.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """
                [custom-tool]
                name = Custom Tool
                category = utilities
                winget_id = Vendor.CustomTool
                source = winget
                requires_uac = false
                """);

            var added = EssentialsConfigService.SyncMissingDefaults(path);
            Assert.Equal(27, added.Count);

            var (apps, _) = EssentialsConfigService.ParseFile(path);
            Assert.Equal(28, apps.Count);
            Assert.Contains(apps, a => a.Id == "custom-tool" && a.WingetId == "Vendor.CustomTool");
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
