using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class IgnoredConfigServiceTests
{
    [Fact]
    public void SkippedVersionAndPauseUntilPoliciesEvaluateCorrectly()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-ign-");
        try
        {
            var path = IgnoredConfigService.EnsureConfig(tempDir.FullName);

            IgnoredConfigService.AddIgnoredApp(path, new IgnoredApp
            {
                Id = "voidtools.everything",
                Name = "Everything",
                Source = "winget",
                SkippedVersion = "1.5.0",
                Reason = "Skipped v1.5.0"
            });

            var now = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(8));
            var pauseUntil = now.AddDays(7).ToString("yyyy-MM-dd");
            IgnoredConfigService.AddIgnoredApp(path, new IgnoredApp
            {
                Id = "winget:git.git",
                Name = "Git",
                Source = "winget",
                PauseUntil = pauseUntil,
                Reason = "Paused 7d"
            });

            var (_, byId) = IgnoredConfigService.ParseFile(path);
            Assert.True(byId.TryGetValue("voidtools.everything", out var skipEntry));
            Assert.Equal((false, true), IgnoredConfigService.EvaluatePolicy(skipEntry, true, "v1.5.0", now));
            Assert.Equal((false, false), IgnoredConfigService.EvaluatePolicy(skipEntry, true, "1.6.0", now));

            Assert.True(byId.TryGetValue("winget:git.git", out var pauseEntry));
            Assert.True(IgnoredConfigService.IsPausedActive(pauseEntry, now));
            Assert.Equal((false, true), IgnoredConfigService.EvaluatePolicy(pauseEntry, true, "2.50.0", now));
            Assert.Equal((false, false), IgnoredConfigService.EvaluatePolicy(pauseEntry, true, "2.50.0", now.AddDays(10)));

            var (removed, found) = IgnoredConfigService.RemoveIgnoredApp(path, "winget:git.git");
            Assert.True(found);
            Assert.Equal("Git", removed?.Name);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ConfigServicesStoreFilesInDataSubfolderAndMigrateLegacyRootFiles()
    {
        var tempDir = Directory.CreateTempSubdirectory("unidevui-v2-data-migrate-");
        try
        {
            var legacyPkg = Path.Combine(tempDir.FullName, "packages.conf");
            var legacyEss = Path.Combine(tempDir.FullName, "essentials.conf");
            var legacyIgn = Path.Combine(tempDir.FullName, "ignored_updates.conf");

            File.WriteAllText(legacyPkg, """
                [custom_rt]
                name = Legacy Runtime
                category = core
                version 1.0.0 = https://example.com/rt.zip
                """);
            File.WriteAllText(legacyEss, """
                [custom_app]
                name = Legacy Essential
                category = utilities
                winget_id = Vendor.LegacyApp
                source = winget
                requires_uac = false
                """);
            File.WriteAllText(legacyIgn, """
                [legacy.app]
                name = Legacy Ignored
                source = winget
                reason = Keep on hold
                """);

            var newPkg = PackagesConfigService.EnsureConfig(tempDir.FullName);
            var newEss = EssentialsConfigService.EnsureConfig(tempDir.FullName);
            var newIgn = IgnoredConfigService.EnsureConfig(tempDir.FullName);

            var dataDir = Path.Combine(tempDir.FullName, "data");
            Assert.Equal(Path.Combine(dataDir, "packages.conf"), newPkg);
            Assert.Equal(Path.Combine(dataDir, "essentials.conf"), newEss);
            Assert.Equal(Path.Combine(dataDir, "ignored_updates.conf"), newIgn);

            Assert.True(File.Exists(newPkg));
            Assert.True(File.Exists(newEss));
            Assert.True(File.Exists(newIgn));
            Assert.False(File.Exists(legacyPkg));
            Assert.False(File.Exists(legacyEss));
            Assert.False(File.Exists(legacyIgn));

            Assert.Contains(PackagesConfigService.ParseFile(newPkg).Packages, p => p.Id == "custom_rt");
            Assert.Contains(EssentialsConfigService.ParseFile(newEss).Apps, a => a.WingetId == "Vendor.LegacyApp");
            Assert.True(IgnoredConfigService.ParseFile(newIgn).ById.ContainsKey("legacy.app"));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
