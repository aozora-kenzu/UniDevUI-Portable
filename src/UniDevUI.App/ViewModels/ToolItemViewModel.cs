using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniDevUI.App.Services;
using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.App.ViewModels;

public sealed partial class ToolItemViewModel : ObservableObject
{
    private readonly LocalizationService _l;
    private readonly Func<string, string, string?, Task> _onRunActionAsync;
    private readonly Func<string, Task> _onAddBinToPathAsync;
    private readonly ToolStatus _status;
    private bool _isBusy;

    public ToolItemViewModel(
        ToolStatus status,
        bool isBusy,
        LocalizationService localization,
        Func<string, string, string?, Task> onRunActionAsync,
        Func<string, Task> onAddBinToPathAsync,
        string? initialVariant = null)
    {
        _status = status;
        _l = localization;
        _isBusy = isBusy;
        _onRunActionAsync = onRunActionAsync;
        _onAddBinToPathAsync = onAddBinToPathAsync;

        Id = status.Id;
        Name = status.Name;
        Category = status.Category;
        BinDir = status.BinDir;
        InPath = status.InPath;
        Description = status.Description;
        Requires = status.Requires;

        Variants = new ObservableCollection<ToolVariantStatus>(status.Variants);
        if (Variants.Count > 0)
        {
            var preferredKey = !string.IsNullOrWhiteSpace(initialVariant)
                ? initialVariant
                : status.DefaultVariant;
            _selectedVariant = Variants.FirstOrDefault(v => string.Equals(v.Key, preferredKey, StringComparison.OrdinalIgnoreCase))
                ?? Variants[0];
        }

        _ = LoadIconAsync();
    }

    public string Id { get; }
    public string Name { get; }
    public string Category { get; }
    public string BinDir { get; }
    public bool InPath { get; }
    public string Description { get; }
    public string Requires { get; }
    public string IconMonogram => IconDatabaseService.BuildMonogram(Name, Id);

    public ObservableCollection<ToolVariantStatus> Variants { get; }
    public bool HasVersionChoices => Variants.Count > 1;
    public string VersionSelectorLabel => _l.LabelBuildToolsVersion;
    public string VersionRecommendedNote => Id == "vsbuildtools" ? _l.BuildToolsRecommendedNote : string.Empty;
    public bool HasVersionRecommendedNote => !string.IsNullOrEmpty(VersionRecommendedNote);

    [ObservableProperty]
    private ToolVariantStatus? _selectedVariant;

    partial void OnSelectedVariantChanged(ToolVariantStatus? value)
    {
        OnPropertyChanged(nameof(Installed));
        OnPropertyChanged(nameof(IsNotInstalled));
        OnPropertyChanged(nameof(Version));
        OnPropertyChanged(nameof(RawVersion));
        OnPropertyChanged(nameof(LatestVersion));
        OnPropertyChanged(nameof(VersionStatus));
        OnPropertyChanged(nameof(Location));
        OnPropertyChanged(nameof(CommandHint));
        OnPropertyChanged(nameof(DownloadSize));
        OnPropertyChanged(nameof(InstalledColText));
        OnPropertyChanged(nameof(LatestColText));
        OnPropertyChanged(nameof(StatusDotGreen));
        OnPropertyChanged(nameof(StatusDotAmber));
        OnPropertyChanged(nameof(StatusDotMuted));
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(HasComparisonInfo));
        OnPropertyChanged(nameof(ComparisonText));
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(IsStatusUpToDate));
        OnPropertyChanged(nameof(IsStatusOutdated));
        OnPropertyChanged(nameof(IsStatusAhead));
        OnPropertyChanged(nameof(ShowStatusPill));
        OnPropertyChanged(nameof(StatusPillText));
        OnPropertyChanged(nameof(HasLocation));
        OnPropertyChanged(nameof(LocationText));
        OnPropertyChanged(nameof(CommandDisplay));
        OnPropertyChanged(nameof(SizePillText));
        OnPropertyChanged(nameof(HasSizePill));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(CanFix));
        OnPropertyChanged(nameof(ShowAddBinToPath));
        OnPropertyChanged(nameof(CanAddBinToPath));
    }

    public bool Installed => SelectedVariant?.Installed ?? _status.Installed;
    public string Version => SelectedVariant?.Version ?? _status.Version;
    public string RawVersion => SelectedVariant?.RawVersion ?? _status.RawVersion;
    public string LatestVersion => SelectedVariant?.LatestVersion ?? _status.LatestVersion;
    public string VersionStatus => SelectedVariant?.VersionStatus ?? _status.VersionStatus;
    public string Location => SelectedVariant?.Location ?? _status.Location;
    public string CommandHint => SelectedVariant?.CommandHint ?? _status.CommandHint;
    public long DownloadSize => SelectedVariant?.DownloadSize ?? _status.DownloadSize;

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
        var bmp = await AppIconCacheService.Default.GetPackageIconAsync(Category, Id, Name).ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => IconBitmap = bmp);
        }
    }

    public string InstalledColText => Installed
        ? (!string.IsNullOrEmpty(RawVersion) ? $"v{RawVersion}" : (!string.IsNullOrEmpty(Version) ? Version : _l.BadgeDetected))
        : "—";
    public string LatestColText => !string.IsNullOrEmpty(LatestVersion) ? $"v{LatestVersion}" : "—";
    public bool StatusDotGreen => Installed && !HasUpdate;
    public bool StatusDotAmber => Installed && HasUpdate;
    public bool StatusDotMuted => !Installed;

    public bool IsNotInstalled => !Installed;
    public string CategoryBadge => Category switch
    {
        "sdk" => _l.BadgeSdk,
        "pkgmgr" => _l.BadgePkgMgr,
        _ => _l.BadgeCli,
    };

    public bool HasRequires => !string.IsNullOrWhiteSpace(Requires);
    public string StatusBadgeText => Installed
        ? (string.IsNullOrWhiteSpace(Version) ? _l.BadgeUnknown : Version)
        : _l.BadgeNotInstalled;

    public bool HasComparisonInfo => Installed || !string.IsNullOrEmpty(LatestVersion);
    public string ComparisonText
    {
        get
        {
            var localText = Installed
                ? (!string.IsNullOrEmpty(RawVersion) ? $"v{RawVersion}" : Version)
                : _l.BadgeNotInstalled;
            var latestText = !string.IsNullOrEmpty(LatestVersion) ? $"v{LatestVersion}" : "-";
            return $"{_l.LabelInstalled}: {localText}   ·   {_l.LabelLatest} {latestText}";
        }
    }

    public bool HasUpdate => Installed && VersionStatus == "outdated";
    public bool IsStatusUpToDate => Installed && VersionStatus == "uptodate";
    public bool IsStatusOutdated => Installed && VersionStatus == "outdated";
    public bool IsStatusAhead => Installed && VersionStatus == "ahead";
    public bool ShowStatusPill => IsStatusUpToDate || IsStatusOutdated || IsStatusAhead;
    public string StatusPillText => VersionStatus switch
    {
        "uptodate" => _l.BadgeUpToDate,
        "outdated" => _l.BadgeOutdated,
        "ahead" => _l.BadgeAhead,
        _ => string.Empty,
    };

    public bool HasLocation => !string.IsNullOrWhiteSpace(Location);
    public string LocationText => $"{_l.LabelLocation} {Location}";
    public string CommandDisplay => $"$ {CommandHint}";

    public bool ShowAddBinToPath => Installed && !InPath && !string.IsNullOrWhiteSpace(BinDir);
    public string AddBinToPathText => $"PATH + {BinDir}";

    public string SizePillText => Id switch
    {
        "webview2" when DownloadSize > 0 => $"↓ {SizeProbeService.FormatBytes(DownloadSize)}",
        "webview2" => "~1.8 MB",
        "vsbuildtools" when DownloadSize > 0 => $"↓ {SizeProbeService.FormatBytes(DownloadSize)} + VCTools",
        "vsbuildtools" => "Bootstrapper + VCTools",
        "wails2" or "wails3" => "go install @latest",
        "tauri" => "cargo install (compile)",
        "scoop" => "User-space (PowerShell)",
        "choco" => "Admin (UAC)",
        "npm" => "npm install -g",
        "pnpm" => "npm / ~40 MB (.exe)",
        "bun" => "↓ ~40 MB (.zip)",
        "uv" => "↓ ~16 MB (.zip)",
        "pip" => "pip install -U",
        "cargo" => "rustup update",
        "dotnet" => "dotnet tool -g",
        "psgallery" => "PowerShell 7 (winget)",
        _ => string.Empty,
    };
    public bool HasSizePill => !string.IsNullOrEmpty(SizePillText);

    public string InstallButtonText => _l.BtnInstall;
    public string UpdateButtonText => _l.BtnUpdate;
    public string FixButtonText => _l.BtnFix;

    public bool CanInstall => !Installed;
    public bool CanUpdate => Installed && HasUpdate;
    public bool CanFix => Installed;
    public bool CanAddBinToPath => !_isBusy && ShowAddBinToPath;

    public void UpdateBusyState(bool isBusy)
    {
        _isBusy = isBusy;
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanUpdate));
        OnPropertyChanged(nameof(CanFix));
        OnPropertyChanged(nameof(CanAddBinToPath));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(CategoryBadge));
        OnPropertyChanged(nameof(StatusBadgeText));
        OnPropertyChanged(nameof(InstalledColText));
        OnPropertyChanged(nameof(ComparisonText));
        OnPropertyChanged(nameof(StatusPillText));
        OnPropertyChanged(nameof(LocationText));
        OnPropertyChanged(nameof(InstallButtonText));
        OnPropertyChanged(nameof(UpdateButtonText));
        OnPropertyChanged(nameof(FixButtonText));
        OnPropertyChanged(nameof(VersionSelectorLabel));
        OnPropertyChanged(nameof(VersionRecommendedNote));
    }

    [RelayCommand]
    private Task InstallAsync() => _onRunActionAsync(Id, "install", SelectedVariant?.Key);

    [RelayCommand]
    private Task UpdateAsync() => _onRunActionAsync(Id, "update", SelectedVariant?.Key);

    [RelayCommand]
    private Task FixAsync() => _onRunActionAsync(Id, "fix", SelectedVariant?.Key);

    [RelayCommand]
    private Task AddBinDirToPathAsync() => _onAddBinToPathAsync(BinDir);
}
