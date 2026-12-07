using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.App.ViewModels;

public sealed partial class UserPathEntryViewModel : ObservableObject
{
    private readonly LocalizationService _l;
    private readonly Func<int, int, Task> _onMoveAsync;
    private readonly Func<string, Task> _onOpenAsync;
    private readonly Func<int, string, Task> _onRemoveAsync;
    private bool _isBusy;
    private bool _isFiltered;

    public UserPathEntryViewModel(
        UserPathEntry entry,
        int totalCount,
        bool isFiltered,
        bool isBusy,
        LocalizationService localization,
        Func<int, int, Task> onMoveAsync,
        Func<string, Task> onOpenAsync,
        Func<int, string, Task> onRemoveAsync)
    {
        _l = localization;
        _isFiltered = isFiltered;
        _isBusy = isBusy;
        _onMoveAsync = onMoveAsync;
        _onOpenAsync = onOpenAsync;
        _onRemoveAsync = onRemoveAsync;

        Index = entry.Index;
        RawPath = entry.Path;
        Expanded = entry.Expanded;
        Exists = entry.Exists;
        Managed = entry.Managed;
        Duplicate = entry.Duplicate;
        TotalCount = totalCount;
    }

    public int Index { get; }
    public string DisplayIndex => $"#{Index + 1}";
    public string RawPath { get; }
    public string Expanded { get; }
    public bool Exists { get; }
    public bool IsMissing => !Exists;
    public bool Managed { get; }
    public bool Duplicate { get; }
    public int TotalCount { get; }

    public string? ExpandedToolTip => !string.Equals(RawPath, Expanded, StringComparison.OrdinalIgnoreCase) ? Expanded : null;

    public string ManagedBadgeText => _l.PathBadgeManaged;
    public string MissingBadgeText => _l.PathBadgeMissing;
    public string DuplicateBadgeText => _l.PathBadgeDuplicate;
    public string OpenButtonText => _l.PathBtnOpen;
    public string RemoveButtonText => _l.PathBtnRemove;

    public bool CanMoveUp => !_isBusy && !_isFiltered && Index > 0;
    public bool CanMoveDown => !_isBusy && !_isFiltered && Index < TotalCount - 1;
    public bool CanOpen => Exists;
    public bool CanRemove => !_isBusy;

    public void UpdateBusyState(bool isBusy, bool isFiltered)
    {
        _isBusy = isBusy;
        _isFiltered = isFiltered;
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(CanRemove));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(ManagedBadgeText));
        OnPropertyChanged(nameof(MissingBadgeText));
        OnPropertyChanged(nameof(DuplicateBadgeText));
        OnPropertyChanged(nameof(OpenButtonText));
        OnPropertyChanged(nameof(RemoveButtonText));
    }

    [RelayCommand]
    private Task MoveUpAsync() => _onMoveAsync(Index, -1);

    [RelayCommand]
    private Task MoveDownAsync() => _onMoveAsync(Index, 1);

    [RelayCommand]
    private Task OpenFolderAsync() => _onOpenAsync(RawPath);

    [RelayCommand]
    private Task RemoveAsync() => _onRemoveAsync(Index, RawPath);
}
