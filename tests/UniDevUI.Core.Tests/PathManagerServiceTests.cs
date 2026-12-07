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
}
