using UniDevUI.Core.Services;

namespace UniDevUI.Core.Tests;

public sealed class PathManagerServiceTests
{
    [Fact]
    public void SplitAndNormalizePathHandleQuotesSlashesAndWhitespace()
    {
        var list = PathManagerService.SplitPathList(@" ""C:\Tools\bin\"" ; ; %USERPROFILE%\go\bin ; ");
        Assert.Equal(2, list.Count);
        Assert.Equal(@"C:\Tools\bin\", list[0]);
        Assert.Equal(@"%USERPROFILE%\go\bin", list[1]);

        Assert.Equal(@"C:\Tools\bin", PathManagerService.NormalizePath(@" ""C:\Tools\bin\"" "));
        Assert.Equal(@"C:\", PathManagerService.NormalizePath(@"C:\"));
    }

    [Fact]
    public void CompareSemverAndBranchPrefixWorkAccurately()
    {
        Assert.Equal(0, PathManagerService.CompareSemver("v24.22.3", "24.22.3"));
        Assert.True(PathManagerService.CompareSemver("24.22.3", "24.22.4") < 0);
        Assert.True(PathManagerService.CompareSemver("8.5.13", "8.4.28") > 0);
        Assert.Equal(0, PathManagerService.CompareSemver("1.2", "1.2.0"));

        Assert.Equal("8.5", PathManagerService.VersionBranchPrefix("php", "8.5.13"));
        Assert.Equal("1.27", PathManagerService.VersionBranchPrefix("go", "go1.27.4"));
        Assert.Equal("24", PathManagerService.VersionBranchPrefix("node", "v24.22.3"));
    }

    [Fact]
    public void ComputeUpdatedAndRemovedAppPathManageEntriesWithoutTouchRegistry()
    {
        var baseDir = @"C:\AppPath";
        var initial = new List<string>
        {
            @"%USERPROFILE%\bin",
            @"C:\AppPath\node\22.23.5",
            @"C:\Tools",
        };

        // Replacing existing managed node version keeps slot and updates path
        var switched = PathManagerService.ComputeUpdatedAppPath(initial, baseDir, "node", @"C:\AppPath\node\24.22.3");
        Assert.Equal(3, switched.Count);
        Assert.Equal(@"C:\AppPath\node\24.22.3", switched[1]);
        Assert.Equal(@"%USERPROFILE%\bin", switched[0]);

        // Adding new app prepends to give priority
        var added = PathManagerService.ComputeUpdatedAppPath(switched, baseDir, "go", @"C:\AppPath\go\1.27.4\bin");
        Assert.Equal(@"C:\AppPath\go\1.27.4\bin", added[0]);

        // Removing app deletes only its managed entries
        var (afterRemove, removed) = PathManagerService.ComputeRemovedAppPath(added, baseDir, "node");
        Assert.True(removed);
        Assert.DoesNotContain(afterRemove, p => p.Contains(@"\node\", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(@"%USERPROFILE%\bin", afterRemove);
    }

    [Fact]
    public void SwapRemoveAndCleanPathEntriesWorkCorrectly()
    {
        var entries = new List<string> { @"C:\A", @"C:\B", @"C:\a\", @"C:\Missing" };

        var (swapped, moved) = PathManagerService.SwapPathEntries(entries, 1, -1);
        Assert.True(moved);
        Assert.Equal(@"C:\B", swapped[0]);
        Assert.Equal(@"C:\A", swapped[1]);

        var (afterRem, wasRemoved) = PathManagerService.RemovePathEntryFromList(swapped, 3, @"C:\Missing");
        Assert.True(wasRemoved);
        Assert.Equal(3, afterRem.Count);

        var (kept, cleaned) = PathManagerService.FilterCleanPathEntries(
            entries,
            raw => !raw.Contains("Missing", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, kept.Count);
        Assert.Equal(2, cleaned.Count); // C:\a\ duplicate + C:\Missing missing
    }

    [Fact]
    public void ValidatePathLengthBackupAndShellValidatorEnforceSecurityBounds()
    {
        Assert.False(PathManagerService.ValidatePathLength(@"C:\Tools;C:\AppPath\node\24.0.0"));
        Assert.True(PathManagerService.ValidatePathLength(new string('A', PathManagerService.WarnPathLength + 10)));
        Assert.Throws<InvalidOperationException>(() =>
            PathManagerService.ValidatePathLength(new string('A', PathManagerService.MaxPathLength + 1)));

        var tempDir = Directory.CreateTempSubdirectory("unidevui-pathbak-");
        try
        {
            var backupFile = Path.Combine(tempDir.FullName, "path_backup.json");
            Assert.False(PathManagerService.HasPreviousPathBackup(backupFile));

            PathManagerService.SavePathBackup(@"C:\Alpha;%USERPROFILE%\bin", Microsoft.Win32.RegistryValueKind.ExpandString, backupFile);
            Assert.True(PathManagerService.HasPreviousPathBackup(backupFile));
            var loaded = PathManagerService.LoadPathBackup(backupFile);
            Assert.NotNull(loaded);
            Assert.Equal(@"C:\Alpha;%USERPROFILE%\bin", loaded!.RawPath);

            Assert.True(ShellLaunchValidator.TryValidateHttpUrl("https://github.com/aozora-kenzu/UniDevUI-Portable", out _));
            Assert.False(ShellLaunchValidator.TryValidateHttpUrl("ms-msdt:/id PCWDiagnostic", out _));
            Assert.False(ShellLaunchValidator.TryValidateHttpUrl("file:///C:/Windows/win.ini", out _));

            var sampleFile = Path.Combine(tempDir.FullName, "test.conf");
            File.WriteAllText(sampleFile, "ok");
            Assert.True(ShellLaunchValidator.TryValidateExistingPath(sampleFile, out _));
            Assert.False(ShellLaunchValidator.TryValidateExistingPath("ms-settings:windowsupdate", out _));
            Assert.False(ShellLaunchValidator.TryValidateExistingPath(Path.Combine(tempDir.FullName, "nonexistent.conf"), out _));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void FilterCleanPathEntriesPreservesUnmountedDirsAndStripsMalformedDuplicates()
    {
        var entries = new List<string>
        {
            @"E:\RemovableDrive\bin",
            @"%USERPROFILE%\.cargo\bin",
            @"E:\RemovableDrive\bin\",
            "bad|pipe>path",
            "   ",
        };

        Assert.True(PathManagerService.IsMalformedPathEntry("bad|pipe>path"));
        Assert.False(PathManagerService.IsMalformedPathEntry(@"%USERPROFILE%\.cargo\bin"));

        var (kept, removed) = PathManagerService.FilterCleanPathEntries(entries, existsFn: null, PathManagerService.ExpandPathEntry);
        Assert.Equal(2, kept.Count);
        Assert.Equal(@"E:\RemovableDrive\bin", kept[0]);
        Assert.Equal(@"%USERPROFILE%\.cargo\bin", kept[1]);
        Assert.Equal(3, removed.Count); // duplicate E:\RemovableDrive\bin\, bad|pipe>path, whitespace
    }
}
