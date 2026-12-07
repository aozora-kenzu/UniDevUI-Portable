using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class SettingsServiceTests
{
    [Fact]
    public void DefaultsAndNormalizationMatchV1Contract()
    {
        var def = SettingsService.DefaultSettings();
        Assert.Equal(@"C:\AppPath", def.BaseDir);
        Assert.Equal("en", def.Language);
        Assert.Equal("ask", def.CloseAction);
        Assert.False(def.AutoStart);
        Assert.True(def.StartInTray);
        Assert.True(def.AutoCheckUpdates);
        Assert.Equal(6, def.AutoCheckIntervalHours);
        Assert.True(def.DelayStartupScan);

        var normalized = SettingsService.Normalize(new AppSettings
        {
            BaseDir = " ",
            Language = "ID",
            CloseAction = "invalid",
            AutoCheckIntervalHours = 99
        });
        Assert.Equal(@"C:\AppPath", normalized.BaseDir);
        Assert.Equal("id", normalized.Language);
        Assert.Equal("ask", normalized.CloseAction);
        Assert.Equal(24, normalized.AutoCheckIntervalHours);
    }

    [Fact]
    public void JsonRoundTripUsesV1CamelCaseKeys()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-set-");
        try
        {
            var path = Path.Combine(tempDir.FullName, "settings.json");
            SettingsService.Save(new AppSettings
            {
                BaseDir = @"D:\Tools\AppPath",
                Language = "id",
                CloseAction = "tray",
                AutoStart = true,
                StartInTray = true,
                AutoCheckUpdates = true,
                AutoCheckIntervalHours = 12,
                DelayStartupScan = false,
                LastCheckUnix = 1795780000
            }, path);

            var raw = File.ReadAllText(path);
            Assert.Contains("\"baseDir\"", raw);
            Assert.Contains("\"lastCheckUnix\"", raw);

            var loaded = SettingsService.Load(path);
            Assert.Equal(Path.GetFullPath(@"D:\Tools\AppPath"), loaded.BaseDir);
            Assert.Equal("id", loaded.Language);
            Assert.Equal("tray", loaded.CloseAction);
            Assert.Equal(12, loaded.AutoCheckIntervalHours);
            Assert.Equal(1795780000, loaded.LastCheckUnix);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void CorruptSettingsFileIsPreservedBeforeDefaultFallback()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-corrupt-");
        try
        {
            var path = Path.Combine(tempDir.FullName, "settings.json");
            File.WriteAllText(path, "{ broken json !!!");

            var loaded = SettingsService.Load(path);
            Assert.Equal("en", loaded.Language);

            var backups = Directory.GetFiles(tempDir.FullName, "settings.json.corrupt-*");
            Assert.Single(backups);
            Assert.Equal("{ broken json !!!", File.ReadAllText(backups[0]));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
