using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniDevUI.App.Services;
using UniDevUI.Core.Services;

namespace UniDevUI.App.ViewModels;

public sealed partial class SearchResultItemViewModel : ObservableObject
{
    private readonly LocalizationService _l;
    private readonly Func<string, string, string, string, string, Task> _onRunActionAsync;
    private readonly Func<string, string, string, Task> _onPinToEssentialsAsync;
    private readonly Func<string, string, string, string, Task> _onDetailsAsync;
    private bool _isBusy;

    public SearchResultItemViewModel(
        string manager,
        string sourceGroup,
        string id,
        string name,
        string version,
        string source,
        string description,
        bool installed,
        string installedVer,
        string availableVer,
        bool hasUpdate,
        string matchedBy,
        IReadOnlyList<string> targetManagers,
        bool isBusy,
        LocalizationService localization,
        Func<string, string, string, string, string, Task> onRunActionAsync,
        Func<string, string, string, Task> onPinToEssentialsAsync,
        Func<string, string, string, string, Task> onDetailsAsync,
        string iconUrl = "",
        string homepage = "")
    {
        _l = localization;
        _isBusy = isBusy;
        _onRunActionAsync = onRunActionAsync;
        _onPinToEssentialsAsync = onPinToEssentialsAsync;
        _onDetailsAsync = onDetailsAsync;

        Manager = manager;
        SourceGroup = sourceGroup;
        Id = id;
        Name = name;
        Version = WingetService.CleanInstalledVersion(version);
        Source = source;
        Description = description;
        Installed = installed;
        InstalledVer = WingetService.CleanInstalledVersion(installedVer);
        AvailableVer = WingetService.CleanInstalledVersion(availableVer);
        HasUpdate = hasUpdate;
        MatchedBy = matchedBy;
        IconUrl = iconUrl;
        Homepage = homepage;
        IconMonogram = IconDatabaseService.BuildMonogram(name, id);

        var mgrChoices = targetManagers.Count > 0 ? targetManagers : [manager];
        TargetManagers = new ObservableCollection<string>(mgrChoices);
        _selectedTargetManager = mgrChoices.Contains(manager, StringComparer.OrdinalIgnoreCase)
            ? manager
            : mgrChoices[0];
        _ = LoadIconAsync();
    }

    public string Manager { get; }
    public string SourceGroup { get; }
    public string ManagerBadge => Manager.ToUpperInvariant();
    public string Id { get; }
    public string Name { get; }
    public string IconUrl { get; }
    public string Homepage { get; }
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
            .GetPackageIconAsync(Manager, Id, Name, IconUrl, homepageUrl: Homepage, allowSystemIcon: Installed)
            .ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => IconBitmap = bmp);
        }
    }
    public string Version { get; }
    public string Source { get; }
    public string Description { get; }
    public bool Installed { get; }
    public bool IsNotInstalled => !Installed;
    public string InstalledVer { get; }
    public string AvailableVer { get; }
    public bool HasUpdate { get; }
    public string MatchedBy { get; }

    public ObservableCollection<string> TargetManagers { get; }
    public bool HasMultipleTargetManagers => !Installed && TargetManagers.Count > 1;

    [ObservableProperty]
    private string? _selectedTargetManager;

    public bool IsWinget => string.Equals(Manager, PackageManagerHubService.ManagerWinget, StringComparison.OrdinalIgnoreCase);
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    public bool HasSource => !string.IsNullOrWhiteSpace(Source);

    public string VersionBadgeText => !string.IsNullOrWhiteSpace(Version)
        ? $"v{Version}"
        : (string.Equals(Source, "msstore", StringComparison.OrdinalIgnoreCase) ? "Store" : "latest");
    public string InstalledBadgeText => HasUpdate
        ? $"{(!string.IsNullOrEmpty(InstalledVer) ? $"v{InstalledVer}" : _l.BadgeDetected)} → v{AvailableVer}"
        : (!string.IsNullOrEmpty(InstalledVer) ? $"v{InstalledVer}" : _l.BadgeDetected);

    public string StatusColText => Installed ? InstalledBadgeText : _l.BadgeNotInstalled;
    public bool StatusDotGreen => Installed && !HasUpdate;
    public bool StatusDotAmber => Installed && HasUpdate;
    public bool StatusDotMuted => IsNotInstalled;

    public string InstallButtonText => _l.BtnInstall;
    public string UpdateButtonText => _l.BtnUpdate;
    public string PinButtonText => _l.BtnPinToEssentials;
    public string DetailsButtonText => _l.BtnDetails;

    public bool CanInstall => !Installed;
    public bool CanUpdate => Installed && HasUpdate;
    public bool CanPin => !_isBusy && IsWinget;
    public bool CanShowDetails => true;

    public void UpdateBusyState(bool isBusy)
    {
        _isBusy = isBusy;
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(CanPin));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(InstalledBadgeText));
        OnPropertyChanged(nameof(StatusColText));
        OnPropertyChanged(nameof(InstallButtonText));
        OnPropertyChanged(nameof(UpdateButtonText));
        OnPropertyChanged(nameof(PinButtonText));
        OnPropertyChanged(nameof(DetailsButtonText));
    }

    [RelayCommand]
    private Task InstallAsync() =>
        _onRunActionAsync(SelectedTargetManager ?? Manager, Id, Name, Source, "install");

    [RelayCommand]
    private Task UpdateAsync() =>
        _onRunActionAsync(Manager, Id, Name, Source, "update");

    [RelayCommand]
    private Task PinToEssentialsAsync() =>
        _onPinToEssentialsAsync(Name, Id, Source);

    [RelayCommand]
    private Task DetailsAsync() =>
        _onDetailsAsync(Manager, Id, Name, Source);
}
