using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniDevUI.App.Services;
using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.App.ViewModels;

public sealed class RuntimeVersionOption
{
    public string Version { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public long DownloadSize { get; init; }
    public bool Installed { get; init; }
    public bool Active { get; init; }
    public string BinDir { get; init; } = string.Empty;

    public string SizeText => DownloadSize > 0 ? SizeProbeService.FormatBytes(DownloadSize) : string.Empty;

    public string DisplayLabel
    {
        get
        {
            var sizePart = DownloadSize > 0 ? $" ({SizeProbeService.FormatBytes(DownloadSize)})" : string.Empty;
            var tag = Active ? " [Active]" : Installed ? " [Installed]" : string.Empty;
            return $"v{Version}{sizePart}{tag}";
        }
    }

    public override string ToString() => DisplayLabel;
}

public sealed partial class RuntimePackageItemViewModel : ObservableObject
{
    private readonly LocalizationService _l;
    private readonly Func<string, string, Task> _onDownloadAsync;
    private readonly Func<string, string, Task> _onAddToPathAsync;
    private readonly Func<string, Task> _onRemoveFromPathAsync;
    private readonly Func<string, string, Task> _onDeleteVersionAsync;

    private bool _isBusy;

    public RuntimePackageItemViewModel(
        AppPackage pkg,
        IReadOnlyList<RuntimeVersionOption> versions,
        string activeVer,
        string activeDir,
        string latestVer,
        string winActiveVer,
        string winActivePath,
        string winActiveScope,
        string versionStatus,
        string branchPrefix,
        string branchLatestVer,
        string branchStatus,
        ConflictInfo? conflict,
        string? preferredSelectedVersion,
        bool isBusy,
        LocalizationService localization,
        Func<string, string, Task> onDownloadAsync,
        Func<string, string, Task> onAddToPathAsync,
        Func<string, Task> onRemoveFromPathAsync,
        Func<string, string, Task> onDeleteVersionAsync)
    {
        _l = localization;
        _isBusy = isBusy;
        _onDownloadAsync = onDownloadAsync;
        _onAddToPathAsync = onAddToPathAsync;
        _onRemoveFromPathAsync = onRemoveFromPathAsync;
        _onDeleteVersionAsync = onDeleteVersionAsync;

        Id = pkg.Id;
        Name = pkg.Name;
        Category = pkg.Category;
        CategoryLabel = pkg.CategoryLabel;
        Binary = pkg.Binary;
        BinSubdir = pkg.BinSubdir;
        LtsProvider = pkg.LtsProvider;
        Description = pkg.Description;

        ActiveVer = activeVer;
        ActiveDir = activeDir;
        LatestVer = latestVer;
        WinActiveVer = winActiveVer;
        WinActivePath = winActivePath;
        WinActiveScope = winActiveScope;
        VersionStatus = versionStatus;
        BranchPrefix = branchPrefix;
        BranchLatestVer = branchLatestVer;
        BranchStatus = branchStatus;
        Conflict = conflict;

        Versions = new ObservableCollection<RuntimeVersionOption>(versions);
        _selectedVersion = PickDefaultSelectedVersion(versions, preferredSelectedVersion, activeVer);
        _ = LoadIconAsync();
    }

    public string Id { get; }
    public string Name { get; }
    public string Category { get; }
    public string CategoryLabel { get; }
    public string Binary { get; }
    public string BinSubdir { get; }
    public string LtsProvider { get; }
    public string Description { get; }
    public string IconMonogram => IconDatabaseService.BuildMonogram(Name, Id);

    [ObservableProperty]
    private Bitmap? _iconBitmap;

    public bool HasIconBitmap => IconBitmap is not null;
    public bool ShowIconFallback => IconBitmap is null;

    partial void OnIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasIconBitmap));
        OnPropertyChanged(nameof(ShowIconFallback));
    }

    private async Task LoadIconAsync()
    {
        var bmp = await AppIconCacheService.Default.GetPackageIconAsync("runtime", Id, Name).ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => IconBitmap = bmp);
        }
    }
    public string ActiveVer { get; }
    public string ActiveDir { get; }
    public string LatestVer { get; }
    public string WinActiveVer { get; }
    public string WinActivePath { get; }
    public string WinActiveScope { get; }
    public string VersionStatus { get; }
    public string BranchPrefix { get; }
    public string BranchLatestVer { get; }
    public string BranchStatus { get; }
    public ConflictInfo? Conflict { get; }

    public ObservableCollection<RuntimeVersionOption> Versions { get; }

    [ObservableProperty]
    private RuntimeVersionOption? _selectedVersion;

    public bool IsActiveInPath => !string.IsNullOrEmpty(ActiveVer);
    public bool HasAnyInstalled => Versions.Any(v => v.Installed);
    public bool IsNotInstalled => !IsActiveInPath && !HasAnyInstalled;
    public bool IsExtractedOnly => !IsActiveInPath && HasAnyInstalled;

    public string InstalledColText => !string.IsNullOrEmpty(ActiveVer)
        ? $"v{ActiveVer}"
        : (!string.IsNullOrEmpty(WinActiveVer)
            ? $"v{WinActiveVer}"
            : (HasAnyInstalled ? _l.BadgeExtractedOnly : "—"));

    public string LatestColText => !string.IsNullOrEmpty(LatestVer) ? $"v{LatestVer}" : "—";

    public string SourceColText => !string.IsNullOrEmpty(WinActiveScope) ? WinActiveScope : CategoryLabel;

    public bool StatusDotAmber => IsStatusOutdated;
    public bool StatusDotGreen => IsActiveInPath && !IsStatusOutdated;
    public bool StatusDotBlue => (IsExtractedOnly || IsStatusAhead) && !StatusDotGreen && !StatusDotAmber;
    public bool StatusDotMuted => IsNotInstalled && !StatusDotAmber;

    public string SelectedSizeOrDash => SelectedVersion is { DownloadSize: > 0 } opt ? opt.SizeText : "—";

    public string StatusBadgeText => IsActiveInPath
        ? $"{_l.BadgeActiveInPath} v{ActiveVer}"
        : IsExtractedOnly
            ? _l.BadgeExtractedOnly
            : _l.BadgeNotInstalled;

    public bool HasActiveDir => !string.IsNullOrWhiteSpace(ActiveDir);
    public string ActivePathLine => $"PATH: {ActiveDir}";
    public bool HasConflict => Conflict is not null;
    public string ConflictText => Conflict is null
        ? string.Empty
        : $"⚠ PATH Conflict ({Conflict.Scope}): {Conflict.FullPath}";

    public bool HasWinActiveInfo => !string.IsNullOrEmpty(WinActivePath) || !string.IsNullOrEmpty(LatestVer);
    public string VersionComparisonText
    {
        get
        {
            var activePart = !string.IsNullOrEmpty(WinActiveVer)
                ? $"v{WinActiveVer} ({WinActiveScope})"
                : (!string.IsNullOrEmpty(WinActivePath) ? WinActiveScope : _l.BadgeNotInstalled);
            var latestPart = !string.IsNullOrEmpty(LatestVer) ? $"v{LatestVer}" : "-";
            var branchPart = !string.IsNullOrEmpty(BranchPrefix) && !string.IsNullOrEmpty(BranchLatestVer)
                ? $" | {BranchPrefix}.x: v{BranchLatestVer}"
                : string.Empty;
            return $"{_l.LabelWinActive} {activePart}   ·   {_l.LabelLatest} {latestPart}{branchPart}";
        }
    }

    public bool ShowStatusPill => VersionStatus is "uptodate" or "outdated" or "ahead";
    public bool IsStatusUpToDate => VersionStatus == "uptodate";
    public bool IsStatusOutdated => VersionStatus == "outdated";
    public bool IsStatusAhead => VersionStatus == "ahead";
    public string StatusPillText => VersionStatus switch
    {
        "uptodate" => _l.BadgeUpToDate,
        "outdated" => _l.BadgeOutdated,
        "ahead" => _l.BadgeAhead,
        _ => string.Empty,
    };

    public bool HasSelectedSize => SelectedVersion is { DownloadSize: > 0 };
    public string SelectedSizeText => SelectedVersion is { DownloadSize: > 0 } opt ? $"↓ {opt.SizeText}" : string.Empty;
    public bool HasSelectedUrl => SelectedVersion is not null && !string.IsNullOrWhiteSpace(SelectedVersion.Url);
    public bool IsSelectedInstalled => SelectedVersion?.Installed == true;
    public bool IsSelectedActive => SelectedVersion?.Active == true;

    public string DownloadButtonText => IsSelectedInstalled ? _l.BtnReDownload : _l.BtnDownload;
    public string AddToPathButtonText => IsSelectedActive
        ? _l.BtnActiveInPath
        : IsActiveInPath
            ? _l.BtnSwitchPath
            : _l.BtnAddToPath;
    public string RemoveFromPathButtonText => _l.BtnRemovePath;
    public string DeleteButtonText => _l.BtnDelete;

    public bool CanDownload => HasSelectedUrl;
    public bool CanAddToPath => !_isBusy && IsSelectedInstalled && !IsSelectedActive;
    public bool CanRemoveFromPath => !_isBusy && IsActiveInPath;
    public bool CanDeleteSelected => !_isBusy && IsSelectedInstalled;

    partial void OnSelectedVersionChanged(RuntimeVersionOption? value)
    {
        NotifySelectionDerivedProperties();
    }

    public void UpdateBusyState(bool isBusy)
    {
        _isBusy = isBusy;
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanAddToPath));
        OnPropertyChanged(nameof(CanRemoveFromPath));
        OnPropertyChanged(nameof(CanDeleteSelected));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(InstalledColText));
        OnPropertyChanged(nameof(VersionComparisonText));
        OnPropertyChanged(nameof(StatusPillText));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(AddToPathButtonText));
        OnPropertyChanged(nameof(RemoveFromPathButtonText));
        OnPropertyChanged(nameof(DeleteButtonText));
    }

    [RelayCommand]
    private Task DownloadAsync()
    {
        if (SelectedVersion is null || string.IsNullOrWhiteSpace(SelectedVersion.Url))
        {
            return Task.CompletedTask;
        }
        return _onDownloadAsync(Id, SelectedVersion.Version);
    }

    [RelayCommand]
    private Task AddToPathAsync()
    {
        if (SelectedVersion is null || !SelectedVersion.Installed)
        {
            return Task.CompletedTask;
        }
        return _onAddToPathAsync(Id, SelectedVersion.Version);
    }

    [RelayCommand]
    private Task RemoveFromPathAsync() => _onRemoveFromPathAsync(Id);

    [RelayCommand]
    private Task DeleteVersionAsync()
    {
        if (SelectedVersion is null || !SelectedVersion.Installed)
        {
            return Task.CompletedTask;
        }
        return _onDeleteVersionAsync(Id, SelectedVersion.Version);
    }

    private void NotifySelectionDerivedProperties()
    {
        OnPropertyChanged(nameof(HasSelectedSize));
        OnPropertyChanged(nameof(SelectedSizeText));
        OnPropertyChanged(nameof(SelectedSizeOrDash));
        OnPropertyChanged(nameof(HasSelectedUrl));
        OnPropertyChanged(nameof(IsSelectedInstalled));
        OnPropertyChanged(nameof(IsSelectedActive));
        OnPropertyChanged(nameof(DownloadButtonText));
        OnPropertyChanged(nameof(AddToPathButtonText));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(CanAddToPath));
        OnPropertyChanged(nameof(CanDeleteSelected));
    }

    private static RuntimeVersionOption? PickDefaultSelectedVersion(
        IReadOnlyList<RuntimeVersionOption> versions,
        string? preferred,
        string activeVer)
    {
        if (versions.Count == 0)
        {
            return null;
        }
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            var match = versions.FirstOrDefault(v => string.Equals(v.Version, preferred, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }
        if (!string.IsNullOrWhiteSpace(activeVer))
        {
            var active = versions.FirstOrDefault(v => string.Equals(v.Version, activeVer, StringComparison.OrdinalIgnoreCase));
            if (active is not null)
            {
                return active;
            }
        }
        return versions.FirstOrDefault(v => v.Installed) ?? versions[0];
    }
}
