using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniDevUI.App.Services;
using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.App.ViewModels;

public sealed partial class EssentialAppItemViewModel : ObservableObject
{
    private readonly LocalizationService _l;
    private readonly Func<string, string, string, Task> _onRunActionAsync;
    private readonly Func<string, string, string, string, Task> _onDetailsAsync;
    private readonly Action _onSelectionChanged;
    private bool _isBusy;

    public EssentialAppItemViewModel(
        EssentialApp app,
        bool installed,
        string installedVer,
        string availableVer,
        bool hasUpdate,
        bool updateIgnored,
        string skippedVersion,
        string pauseUntil,
        string versionStatus,
        string matchedBy,
        bool isBusy,
        bool isBatchSelected,
        LocalizationService localization,
        Func<string, string, string, Task> onRunActionAsync,
        Func<string, string, string, string, Task> onDetailsAsync,
        Action onSelectionChanged,
        string iconUrl = "")
    {
        _l = localization;
        _isBusy = isBusy;
        _isSelectedForBatch = isBatchSelected;
        _onRunActionAsync = onRunActionAsync;
        _onDetailsAsync = onDetailsAsync;
        _onSelectionChanged = onSelectionChanged;

        Id = app.Id;
        Name = app.Name;
        Category = app.Category;
        WingetId = app.WingetId;
        Source = app.Source;
        RequiresUac = app.RequiresUac;
        Description = app.Description;
        IconUrl = iconUrl;
        IconMonogram = IconDatabaseService.BuildMonogram(app.Name, app.WingetId);

        Installed = installed;
        InstalledVer = installedVer;
        AvailableVer = availableVer;
        HasUpdate = hasUpdate;
        UpdateIgnored = updateIgnored;
        SkippedVersion = skippedVersion;
        PauseUntil = pauseUntil;
        VersionStatus = versionStatus;
        MatchedBy = matchedBy;

        var verList = new List<string> { "latest" };
        foreach (var v in app.Versions)
        {
            if (!string.IsNullOrWhiteSpace(v) && !verList.Contains(v, StringComparer.OrdinalIgnoreCase))
            {
                verList.Add(v);
            }
        }
        Versions = new ObservableCollection<string>(verList);
        _selectedVersion = verList[0];
        _ = LoadIconAsync();
    }

    public string Id { get; }
    public string Name { get; }
    public string Category { get; }
    public string WingetId { get; }
    public string Source { get; }
    public bool RequiresUac { get; }
    public string Description { get; }
    public string IconUrl { get; }
    public string IconMonogram { get; }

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
        var bmp = await AppIconCacheService.Default
            .GetPackageIconAsync(PackageManagerHubService.ManagerWinget, WingetId, Name, IconUrl, allowSystemIcon: Installed)
            .ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => IconBitmap = bmp);
        }
    }
    public bool Installed { get; }
    public bool IsNotInstalled => !Installed;
    public string InstalledVer { get; }
    public string AvailableVer { get; }
    public bool HasUpdate { get; }
    public bool UpdateIgnored { get; }
    public string SkippedVersion { get; }
    public string PauseUntil { get; }
    public string VersionStatus { get; }
    public string MatchedBy { get; }

    public ObservableCollection<string> Versions { get; }
    public bool HasVersionChoices => Versions.Count > 1;

    [ObservableProperty]
    private string? _selectedVersion;

    [ObservableProperty]
    private bool _isSelectedForBatch;

    public string StatusBadgeText => !Installed
        ? _l.BadgeNotInstalled
        : !string.IsNullOrEmpty(InstalledVer)
            ? $"v{InstalledVer}"
            : _l.BadgeDetected;

    public bool ShowStatusPill => VersionStatus is "uptodate" or "outdated" or "ahead" or "ignored";
    public bool IsStatusUpToDate => VersionStatus == "uptodate";
    public bool IsStatusOutdated => VersionStatus == "outdated";
    public bool IsStatusAhead => VersionStatus == "ahead";
    public bool IsStatusIgnored => VersionStatus == "ignored";

    public string StatusColText => ShowStatusPill ? StatusPillText : StatusBadgeText;
    public string SourceColText => !string.IsNullOrEmpty(MatchedBy) ? MatchedBy : Source;
    public bool StatusDotGreen => IsStatusUpToDate;
    public bool StatusDotAmber => IsStatusOutdated;
    public bool StatusDotBlue => IsStatusAhead;
    public bool StatusDotPurple => IsStatusIgnored;
    public bool StatusDotMuted => IsNotInstalled;

    public string StatusPillText => VersionStatus switch
    {
        "uptodate" => _l.BadgeUpToDate,
        "outdated" => $"{_l.BadgeOutdated}: v{AvailableVer}",
        "ahead" => _l.BadgeAhead,
        "ignored" => _l.BadgeIgnored,
        _ => string.Empty,
    };

    public bool HasDetectionMeta => Installed && (!string.IsNullOrEmpty(MatchedBy) || !string.IsNullOrEmpty(AvailableVer));
    public string DetectionMetaText
    {
        get
        {
            var via = string.IsNullOrEmpty(MatchedBy) ? "Winget" : MatchedBy;
            var avail = !string.IsNullOrEmpty(AvailableVer) ? $"   ·   {_l.LabelLatest} v{AvailableVer}" : string.Empty;
            var policy = !string.IsNullOrEmpty(PauseUntil)
                ? $"   ·   {_l.BadgePaused} ({PauseUntil})"
                : !string.IsNullOrEmpty(SkippedVersion)
                    ? $"   ·   {_l.BadgeSkipped} v{SkippedVersion}"
                    : string.Empty;
            return $"{via}{avail}{policy}";
        }
    }

    public string InstallButtonText => _l.BtnInstall;
    public string UpdateButtonText => _l.BtnUpdate;
    public string FixButtonText => _l.BtnFix;
    public string UninstallButtonText => _l.BtnUninstall;
    public string DetailsButtonText => _l.BtnDetails;

    public bool CanBatchSelect => !_isBusy && !Installed;
    public bool CanInstall => !Installed;
    public bool CanUpdate => Installed && HasUpdate;
    public bool CanFix => Installed;
    public bool CanUninstall => Installed;

    partial void OnIsSelectedForBatchChanged(bool value) => _onSelectionChanged();

    public void UpdateBusyState(bool isBusy)
    {
        _isBusy = isBusy;
        OnPropertyChanged(nameof(CanBatchSelect));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(CanFix));
        OnPropertyChanged(nameof(CanUninstall));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(StatusPillText));
        OnPropertyChanged(nameof(StatusColText));
        OnPropertyChanged(nameof(DetectionMetaText));
        OnPropertyChanged(nameof(InstallButtonText));
        OnPropertyChanged(nameof(UpdateButtonText));
        OnPropertyChanged(nameof(FixButtonText));
        OnPropertyChanged(nameof(UninstallButtonText));
        OnPropertyChanged(nameof(DetailsButtonText));
    }

    [RelayCommand]
    private Task InstallAsync() => _onRunActionAsync(Id, "install", SelectedVersion ?? "latest");

    [RelayCommand]
    private Task UpdateAsync() => _onRunActionAsync(Id, "update", "latest");

    [RelayCommand]
    private Task FixAsync() => _onRunActionAsync(Id, "fix", SelectedVersion ?? "latest");

    [RelayCommand]
    private Task UninstallAsync() => _onRunActionAsync(Id, "uninstall", "latest");

    [RelayCommand]
    private Task DetailsAsync() => _onDetailsAsync("winget", WingetId, Name, Source);
}
