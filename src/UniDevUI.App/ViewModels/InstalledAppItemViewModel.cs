using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniDevUI.App.Services;
using UniDevUI.Core.Services;

namespace UniDevUI.App.ViewModels;

public sealed partial class InstalledAppItemViewModel : ObservableObject
{
    private readonly LocalizationService _l;
    private readonly Func<string, string, string, string, string, Task> _onRunActionAsync;
    private readonly Func<string, string, string, string, string, Task> _onSkipVersionAsync;
    private readonly Func<string, string, string, string, Task> _onPause7dAsync;
    private readonly Func<string, string, string, string, Task> _onIgnoreAsync;
    private readonly Func<string, string, Task> _onRestoreAsync;
    private readonly Func<string, string, string, string, Task> _onDetailsAsync;
    private readonly Action? _onUpdateSelectionChanged;
    private bool _isBusy;

    public InstalledAppItemViewModel(
        string manager,
        string id,
        string name,
        string installedVer,
        string availableVer,
        string source,
        string description,
        bool hasUpdate,
        bool ignored,
        string skippedVersion,
        string pauseUntil,
        bool wingetPinned,
        string ignoreReason,
        bool managedByWinget,
        bool canUpdate,
        bool canUninstall,
        bool pinnedCurated,
        bool isBusy,
        LocalizationService localization,
        Func<string, string, string, string, string, Task> onRunActionAsync,
        Func<string, string, string, string, string, Task> onSkipVersionAsync,
        Func<string, string, string, string, Task> onPause7dAsync,
        Func<string, string, string, string, Task> onIgnoreAsync,
        Func<string, string, Task> onRestoreAsync,
        Func<string, string, string, string, Task> onDetailsAsync,
        string iconUrl = "",
        bool isSelectedForUpdate = false,
        Action? onUpdateSelectionChanged = null,
        bool isWindowsBuiltIn = false)
    {
        _l = localization;
        _isBusy = isBusy;
        _onRunActionAsync = onRunActionAsync;
        _onSkipVersionAsync = onSkipVersionAsync;
        _onPause7dAsync = onPause7dAsync;
        _onIgnoreAsync = onIgnoreAsync;
        _onRestoreAsync = onRestoreAsync;
        _onDetailsAsync = onDetailsAsync;
        _onUpdateSelectionChanged = onUpdateSelectionChanged;
        _isSelectedForUpdate = isSelectedForUpdate;

        Manager = manager;
        Id = id;
        Name = name;
        InstalledVer = WingetService.CleanInstalledVersion(installedVer);
        AvailableVer = WingetService.CleanInstalledVersion(availableVer);
        Source = source;
        Description = description;
        HasUpdate = hasUpdate;
        Ignored = ignored;
        SkippedVersion = skippedVersion;
        PauseUntil = pauseUntil;
        WingetPinned = wingetPinned;
        IgnoreReason = ignoreReason;
        ManagedByWinget = managedByWinget;
        AllowUpdate = canUpdate;
        AllowUninstall = canUninstall;
        PinnedCurated = pinnedCurated;
        IsWindowsBuiltIn = isWindowsBuiltIn;
        IconUrl = iconUrl;
        IconMonogram = IconDatabaseService.BuildMonogram(name, id);
        _ = LoadIconAsync();
    }

    public string Manager { get; }
    public string ManagerLabel => Manager.ToUpperInvariant();
    public string Id { get; }
    public string SelectionKey => $"{Manager}:{Id}";
    public string Name { get; }
    public string IconUrl { get; }
    public string IconMonogram { get; }

    [ObservableProperty]
    private Bitmap? _iconBitmap;

    [ObservableProperty]
    private bool _isSelectedForUpdate;

    [ObservableProperty]
    private bool _showSelectionCheckbox;

    partial void OnIsSelectedForUpdateChanged(bool value) => _onUpdateSelectionChanged?.Invoke();

    public bool HasIconBitmap => IconBitmap is not null;
    public bool ShowIconFallback => IconBitmap is null;

    partial void OnIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasIconBitmap));
        OnPropertyChanged(nameof(ShowIconFallback));
    }

    private async Task LoadIconAsync()
    {
        var bmp = await AppIconCacheService.Default
            .GetPackageIconAsync(Manager, Id, Name, IconUrl, allowSystemIcon: true)
            .ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => IconBitmap = bmp);
        }
    }
    public string InstalledVer { get; private set; }
    public string AvailableVer { get; private set; }
    public string Source { get; }
    public string Description { get; }
    public bool HasUpdate { get; private set; }
    public bool Ignored { get; }
    public string SkippedVersion { get; }
    public string PauseUntil { get; }
    public bool WingetPinned { get; }
    public string IgnoreReason { get; }
    public bool ManagedByWinget { get; }
    public bool AllowUpdate { get; }
    public bool AllowUninstall { get; }
    public bool PinnedCurated { get; }
    public bool IsWindowsBuiltIn { get; }
    public bool IsUserInstalledApp => !IsWindowsBuiltIn;
    public string AppOriginBadgeText => IsWindowsBuiltIn ? _l.BadgeWindowsBuiltIn : _l.BadgeUserApp;

    public bool IsNotIgnored => !Ignored;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool HasPolicyBadge => Ignored || !string.IsNullOrEmpty(PauseUntil) || !string.IsNullOrEmpty(SkippedVersion) || WingetPinned;
    public bool HasPauseBadge => !string.IsNullOrEmpty(PauseUntil);
    public bool HasSkippedBadge => !string.IsNullOrEmpty(SkippedVersion);

    public string VersionSummaryText => HasUpdate
        ? $"{(!string.IsNullOrEmpty(InstalledVer) ? $"v{InstalledVer}" : _l.BadgeUnknown)}  →  v{AvailableVer}"
        : (!string.IsNullOrEmpty(InstalledVer) ? $"v{InstalledVer}" : _l.BadgeUnknown);

    public string InstalledColText => !string.IsNullOrEmpty(InstalledVer) ? $"v{InstalledVer}" : "—";
    public string AvailableColText => HasUpdate && !string.IsNullOrEmpty(AvailableVer)
        ? $"v{AvailableVer}"
        : (HasPolicyBadge ? PolicyBadgeText : _l.BadgeUpToDate);
    public bool StatusDotAmber => !Ignored && HasUpdate;
    public bool StatusDotPurple => HasPolicyBadge;
    public bool StatusDotGreen => !StatusDotAmber && !StatusDotPurple;

    public string PolicyBadgeText => Ignored
        ? (WingetPinned ? _l.BadgeWingetPinned : _l.BadgeIgnored)
        : !string.IsNullOrEmpty(PauseUntil)
            ? $"{_l.BadgePaused}: {PauseUntil}"
            : !string.IsNullOrEmpty(SkippedVersion)
                ? $"{_l.BadgeSkipped}: v{SkippedVersion}"
                : string.Empty;

    public string UpdateButtonText => _l.BtnUpdate;
    public string SkipButtonText => !string.IsNullOrEmpty(AvailableVer) ? $"{_l.BtnSkipVersion} {AvailableVer}" : _l.BtnSkipVersion;
    public string PauseButtonText => _l.BtnPause7d;
    public string IgnoreButtonText => _l.BtnIgnore;
    public string RestoreButtonText => _l.BtnRestore;
    public string UninstallButtonText => _l.BtnUninstall;
    public string DetailsButtonText => _l.BtnDetails;
    public string CuratedBadgeText => _l.BadgePinned;

    public bool ShowUpdateBtn => !Ignored && HasUpdate && AllowUpdate;
    public bool ShowSkipBtn => !Ignored && HasUpdate && !string.IsNullOrEmpty(AvailableVer);
    public bool ShowPauseBtn => !Ignored && HasUpdate;
    public bool ShowIgnoreBtn => !Ignored;
    public bool ShowRestoreBtn => Ignored || HasPauseBadge || HasSkippedBadge;
    public bool ShowUninstallBtn => AllowUninstall;
    public bool ShowDetailsBtn => Manager != PackageManagerHubService.ManagerWinget || ManagedByWinget;

    public bool CanRunTask => true;
    public bool CanSelectForUpdate => ShowUpdateBtn;
    public bool CanModifyIgnore => !_isBusy;

    public void UpdateBusyState(bool isBusy)
    {
        _isBusy = isBusy;
        OnPropertyChanged(nameof(CanRunTask));
        OnPropertyChanged(nameof(CanModifyIgnore));
    }

    public void MarkOptimisticallyUpdated()
    {
        if (!string.IsNullOrWhiteSpace(AvailableVer))
        {
            InstalledVer = AvailableVer;
        }
        AvailableVer = string.Empty;
        HasUpdate = false;
        IsSelectedForUpdate = false;

        OnPropertyChanged(nameof(InstalledVer));
        OnPropertyChanged(nameof(AvailableVer));
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(VersionSummaryText));
        OnPropertyChanged(nameof(InstalledColText));
        OnPropertyChanged(nameof(AvailableColText));
        OnPropertyChanged(nameof(StatusDotAmber));
        OnPropertyChanged(nameof(StatusDotGreen));
        OnPropertyChanged(nameof(SkipButtonText));
        OnPropertyChanged(nameof(ShowUpdateBtn));
        OnPropertyChanged(nameof(ShowSkipBtn));
        OnPropertyChanged(nameof(ShowPauseBtn));
        OnPropertyChanged(nameof(CanSelectForUpdate));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(VersionSummaryText));
        OnPropertyChanged(nameof(InstalledColText));
        OnPropertyChanged(nameof(AvailableColText));
        OnPropertyChanged(nameof(PolicyBadgeText));
        OnPropertyChanged(nameof(UpdateButtonText));
        OnPropertyChanged(nameof(SkipButtonText));
        OnPropertyChanged(nameof(PauseButtonText));
        OnPropertyChanged(nameof(IgnoreButtonText));
        OnPropertyChanged(nameof(RestoreButtonText));
        OnPropertyChanged(nameof(UninstallButtonText));
        OnPropertyChanged(nameof(DetailsButtonText));
        OnPropertyChanged(nameof(CuratedBadgeText));
        OnPropertyChanged(nameof(AppOriginBadgeText));
    }

    [RelayCommand]
    private Task UpdateAsync() => _onRunActionAsync(Manager, Id, Name, Source, "update");

    [RelayCommand]
    private Task SkipVersionAsync() => _onSkipVersionAsync(Manager, Id, Name, Source, AvailableVer);

    [RelayCommand]
    private Task Pause7DaysAsync() => _onPause7dAsync(Manager, Id, Name, Source);

    [RelayCommand]
    private Task IgnoreAsync() => _onIgnoreAsync(Manager, Id, Name, Source);

    [RelayCommand]
    private Task RestoreAsync() => _onRestoreAsync(Manager, Id);

    [RelayCommand]
    private Task UninstallAsync() => _onRunActionAsync(Manager, Id, Name, Source, "uninstall");

    [RelayCommand]
    private Task DetailsAsync() => _onDetailsAsync(Manager, Id, Name, Source);
}
