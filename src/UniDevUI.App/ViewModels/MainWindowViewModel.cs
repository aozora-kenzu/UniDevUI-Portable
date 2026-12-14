using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniDevUI.App.Services;
using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.App.ViewModels;

public sealed partial class TerminalLogRow : ObservableObject
{
    private readonly TerminalLogEntry _entry;

    public TerminalLogRow(TerminalLogEntry entry, string language)
    {
        _entry = entry;
        UpdateLanguage(language);
    }

    public string Timestamp => _entry.Timestamp;
    public string Level => _entry.Level;
    public string Message { get; private set; } = string.Empty;

    public bool IsError => string.Equals(Level, "ERROR", StringComparison.OrdinalIgnoreCase);
    public bool IsWarn => string.Equals(Level, "WARN", StringComparison.OrdinalIgnoreCase);
    public bool IsOk => string.Equals(Level, "OK", StringComparison.OrdinalIgnoreCase);
    public bool IsCmd => string.Equals(Level, "CMD", StringComparison.OrdinalIgnoreCase);
    public bool IsOut => string.Equals(Level, "STDOUT", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(Level, "STDERR", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(Level, "OUT", StringComparison.OrdinalIgnoreCase);

    public void UpdateLanguage(string language)
    {
        Message = _entry.FormatMessage(language);
        OnPropertyChanged(nameof(Message));
    }
}

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public static readonly string AppVersion = ResolveAppVersion();

    private static string ResolveAppVersion()
    {
        var asm = typeof(MainWindowViewModel).Assembly;
        var info = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plusIdx = info.IndexOf('+');
            return (plusIdx >= 0 ? info[..plusIdx] : info).Trim();
        }

        var ver = asm.GetName().Version;
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "2.0.7";
    }

    private volatile bool _disposed;

    private readonly string _appDir;
    private readonly string _sizeCachePath;
    private readonly string _iconCachePath;
    private readonly ConcurrentDictionary<string, long> _urlSizes;
    private readonly Dictionary<string, string> _selectedVersionByApp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _selectedToolVariantById = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _batchSelectedIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectedUpdateKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _taskGate = new(1, 1);
    private bool _suppressUpdateSelectionSync;

    private AppSettings _settings;
    private List<AppPackage> _allPackages = [];
    private List<RuntimePackageItemViewModel> _allPackageItems = [];
    private List<ToolItemViewModel> _allToolItems = [];
    private List<UserPathEntryViewModel> _allUserPathItems = [];

    private List<EssentialApp> _allEssentials = [];
    private List<EssentialAppItemViewModel> _allEssentialItems = [];
    private List<InstalledAppItemViewModel> _allInstalledItems = [];
    private List<SearchResultItemViewModel> _allSearchResults = [];

    private List<IgnoredApp> _ignoredList = [];
    private Dictionary<string, IgnoredApp> _ignoredMap = new(StringComparer.OrdinalIgnoreCase);

    private WingetEnvStatus _wingetEnv = new(false, string.Empty, string.Empty, ToolsService.IsProcessElevated());
    private Dictionary<string, WingetTableRow> _wingetById = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, WingetTableRow> _wingetByName = new(StringComparer.OrdinalIgnoreCase);
    private List<WingetTableRow> _wingetRows = [];
    private List<RegistryAppEntry> _regApps = [];
    private List<ManagerEnv> _pkgMgrEnvs = [];
    private List<PackageEntry> _pkgMgrRows = [];
    private readonly object _queueLock = new();
    private readonly Queue<PendingQueueWork> _pendingQueue = new();
    private readonly HashSet<string> _activeQueueKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _queueWorkerRunning;
    private int _checkingAppUpdateFlag;
    private int _downloadingAppUpdateFlag;

    private sealed record PendingQueueWork(
        string Key,
        QueueItemViewModel Item,
        CancellationTokenSource Cts,
        Func<Action<ProgressEvent>, CancellationToken, Task<string>> ExecuteAsync);

    private CancellationTokenSource? _activeTaskCts;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _bgSchedulerCts;
    private CancellationTokenSource? _inspectorDetailsCts;
    private string? _lastSelectedRuntimeId;
    private string? _lastSelectedToolId;
    private string? _lastSelectedEssentialId;
    private string? _lastSelectedInstalledKey;
    private string? _lastSelectedSearchKey;
    private int _lastNotifiedUpdateTotal = -1;
    private int _searchToken;
    private int _refreshVersion;
    private int _catalogVersion;
    private int _inspectorDetailsSeq;

    public LocalizationService L { get; } = new();

    public ObservableCollection<RuntimePackageItemViewModel> FilteredPackages { get; } = [];
    public ObservableCollection<ToolItemViewModel> FilteredCliTools { get; } = [];
    public ObservableCollection<ToolItemViewModel> FilteredPkgMgrs { get; } = [];
    public ObservableCollection<ToolItemViewModel> FilteredWorkspaceTools { get; } = [];
    public ObservableCollection<UserPathEntryViewModel> FilteredUserPaths { get; } = [];

    public ObservableCollection<EssentialAppItemViewModel> FilteredEssentials { get; } = [];
    public ObservableCollection<InstalledAppItemViewModel> FilteredInstalledApps { get; } = [];
    public ObservableCollection<SearchResultItemViewModel> FilteredSearchResults { get; } = [];
    public ObservableCollection<TerminalLogRow> TerminalLogs { get; } = [];
    public ObservableCollection<TerminalLogRow> FilteredLogs { get; } = [];
    public ObservableCollection<QueueItemViewModel> ActiveQueueItems { get; } = [];

    public Func<string, string, Task<string?>>? PickFolderAsync { get; set; }
    public Action? ScrollSearchResultsToTop { get; set; }
    public Action? RequestAppRestartExit { get; set; }
    public Action? RequestBeforeRestartRelease { get; set; }
    public Func<bool>? IsWindowHiddenInTray { get; set; }
    public Action<int, string, bool>? OnTrayUpdateStatusChanged { get; set; }
    public Action? OnLanguageChanged { get; set; }
    public Action<string>? CopyTextToClipboard { get; set; }

    public IReadOnlyList<AutoCheckIntervalOption> AutoCheckIntervalOptions { get; } =
    [
        new(0, "Off (Manual)"),
        new(15, "15 min"),
        new(30, "30 min"),
        new(60, "1 hour"),
        new(180, "3 hours"),
        new(360, "6 hours"),
        new(720, "12 hours"),
        new(1440, "24 hours"),
    ];

    public IReadOnlyList<CargoBuildJobsOption> CargoBuildJobsOptions { get; }

    [ObservableProperty]
    private string _primaryTab = "runtimes"; // "runtimes" | "essentials"

    [ObservableProperty]
    private string _activeSection = "runtimes"; // "dashboard" | "runtimes" | "tools" | "apps" | "installed" | "updates" | "search" | "path" | "settings"

    [ObservableProperty]
    private string _toolsSubFilter = "all"; // "all" | "cli" | "pkgmgr"

    [ObservableProperty]
    private bool _isInspectorOpen = true;

    [ObservableProperty]
    private RuntimePackageItemViewModel? _selectedRuntimePackage;

    [ObservableProperty]
    private ToolItemViewModel? _selectedToolItem;

    [ObservableProperty]
    private EssentialAppItemViewModel? _selectedEssentialItem;

    [ObservableProperty]
    private InstalledAppItemViewModel? _selectedInstalledItem;

    [ObservableProperty]
    private SearchResultItemViewModel? _selectedSearchItem;

    [ObservableProperty]
    private string _runtimeCategory = "all";

    [ObservableProperty]
    private string _essentialCategory = "all";

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string _installedSubTab = "updates"; // "updates" | "ignored"

    [ObservableProperty]
    private string _installedOriginTab = "user"; // "user" | "windows" | "all"

    [ObservableProperty]
    private string _installedManagerFilter = "all";

    [ObservableProperty]
    private string _unifiedSearchQuery = string.Empty;

    [ObservableProperty]
    private string _unifiedSearchSourceFilter = "all";

    [ObservableProperty]
    private bool _isSearchingUnified;

    [ObservableProperty]
    private bool _hasUnifiedSearchStarted;

    [ObservableProperty]
    private string _unifiedSearchStatusText = string.Empty;

    [ObservableProperty]
    private bool _isScanningCatalog;

    [ObservableProperty]
    private bool _isWingetAvailable;

    [ObservableProperty]
    private string _wingetVersionText = string.Empty;

    [ObservableProperty]
    private bool _isAdmin;

    [ObservableProperty]
    private bool _isTerminalCollapsed = true;

    [ObservableProperty]
    private bool _isAboutOpen;

    [ObservableProperty]
    private bool _isDetailsOpen;

    [ObservableProperty]
    private bool _isDetailsLoading;

    [ObservableProperty]
    private PackageDetails? _selectedPackageDetails;

    [ObservableProperty]
    private Bitmap? _detailsIconBitmap;

    private int _detailsIconSeq;

    [ObservableProperty]
    private bool _isWindowMaximized;

    [ObservableProperty]
    private bool _closeToTray;

    [ObservableProperty]
    private bool _autoCheckUpdates = true;

    [ObservableProperty]
    private AutoCheckIntervalOption? _selectedAutoCheckInterval;

    [ObservableProperty]
    private CargoBuildJobsOption? _selectedCargoBuildJobs;

    [ObservableProperty]
    private bool _cargoPreferBinstall = true;

    [ObservableProperty]
    private bool _cargoLowPriority = true;

    [ObservableProperty]
    private bool _isCargoBinstallInstalled;

    [ObservableProperty]
    private string _logSearchQuery = string.Empty;

    [ObservableProperty]
    private string _logLevelFilter = "all";

    [ObservableProperty]
    private bool _isUacModalOpen;

    [ObservableProperty]
    private string _uacModalAppName = string.Empty;

    [ObservableProperty]
    private string _uacModalMessage = string.Empty;

    [ObservableProperty]
    private bool _isWingetAccelerated;

    [ObservableProperty]
    private bool _isCheckingAppUpdate;

    [ObservableProperty]
    private bool _isDownloadingAppUpdate;

    [ObservableProperty]
    private bool _hasAppUpdateAvailable;

    [ObservableProperty]
    private string _appUpdateStatusText = string.Empty;

    private AppUpdateInfo? _latestAppUpdateInfo;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isProgressVisible;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _progressStageText = string.Empty;

    [ObservableProperty]
    private string _progressDetailText = string.Empty;

    [ObservableProperty]
    private string _progressTransferText = string.Empty;

    [ObservableProperty]
    private string _lastLtsCheck = string.Empty;

    [ObservableProperty]
    private string _configDirPath = string.Empty;

    [ObservableProperty]
    private string _outputDirPath = AppSettings.DefaultBaseDir;

    [ObservableProperty]
    private int _countAllPackages;

    [ObservableProperty]
    private int _countCorePackages;

    [ObservableProperty]
    private int _countStackPackages;

    [ObservableProperty]
    private int _countActiveRuntimes;

    [ObservableProperty]
    private int _countInstalledTools;

    [ObservableProperty]
    private int _countInstalledPkgMgrs;

    [ObservableProperty]
    private int _countCliTools = 5;

    [ObservableProperty]
    private int _countPkgMgrs = 10;

    [ObservableProperty]
    private int _countUserPaths;

    [ObservableProperty]
    private int _userPathIssueCount;

    [ObservableProperty]
    private int _userPathCleanableCount;

    [ObservableProperty]
    private int _countAllEssentials;

    [ObservableProperty]
    private int _countBrowsers;

    [ObservableProperty]
    private int _countUtilities;

    [ObservableProperty]
    private int _countEditors;

    [ObservableProperty]
    private int _countOffice;

    [ObservableProperty]
    private int _countChat;

    [ObservableProperty]
    private int _countDownloaders;

    [ObservableProperty]
    private int _countIgnored;

    [ObservableProperty]
    private int _updateSelectedCount;

    [ObservableProperty]
    private bool _isAllVisibleUpdatesSelected;

    [ObservableProperty]
    private int _countUpdatesAvailable;

    [ObservableProperty]
    private int _countInstalledTotal;

    [ObservableProperty]
    private int _countUserInstalledApps;

    [ObservableProperty]
    private int _countWindowsBuiltInApps;

    [ObservableProperty]
    private int _countIgnoredOnly;

    [ObservableProperty]
    private int _batchSelectedCount;

    public string DisplayVersion => $"v{AppVersion}";
    public bool IsNotBusy => !IsBusy;
    public bool CanCleanUserPath => !IsBusy && UserPathCleanableCount > 0;
    public bool CanRestorePreviousPath => !IsBusy && PathManagerService.HasPreviousPathBackup();
    public string CleanUserPathButtonText => L.IsIndonesian
        ? $"Bersihkan Masalah ({UserPathCleanableCount})"
        : $"Clean Issues ({UserPathCleanableCount})";
    public string UserPathCountText => $"{CountUserPaths} entries";
    public bool ShowEmptyUserPathMessage => ShowUserPathInspector && FilteredUserPaths.Count == 0;

    public bool ShowInstallWingetButton => !IsWingetAvailable;
    public bool ShowRestartAdminButton => !IsAdmin;
    public bool ShowEssentialsRestartAdmin => IsEssentialsTab && !IsAdmin;
    public bool HasUpdatesAvailable => CountUpdatesAvailable > 0;
    public bool HasUnifiedSearchQuery => !string.IsNullOrEmpty(UnifiedSearchQuery);
    public bool HasActiveQueue => ActiveQueueItems.Count > 0;
    public string QueueHeaderText => $"{L.QueueTitle} ({ActiveQueueItems.Count})";
    public int TerminalLogCount => TerminalLogs.Count;
    public string TerminalStatusText => $"Terminal ({TerminalLogs.Count})";

    public string AppDirPath => _appDir;
    public string AppRepoUrl => AppUpdaterService.RepoUrl;
    public string DeveloperName => "AKZ Team";
    public string DeveloperEmail => "aozora@botsec.dev";
    public string DeveloperWebsite => "https://botsec.dev";
    public string TelegramUrl => "https://t.me/AozoraKZ";
    public string LicenseText => "MIT License (Copyright © 2026 AKZ Team)";
    public string BuiltWithText => ".NET 10 + Avalonia UI 11 (Zero WebView2)";

    public string WingetAcceleratorStatusText => IsWingetAccelerated ? L.WingetAccelEnabled : L.WingetAccelDisabled;
    public string WingetAcceleratorButtonText => IsWingetAccelerated ? L.BtnDisableAccel : L.BtnEnableAccel;
    public string CargoBinstallStatusText => IsCargoBinstallInstalled ? L.CargoBinstallInstalled : L.CargoBinstallMissing;
    public string CargoBinstallButtonText => IsCargoBinstallInstalled ? L.BtnUpdateBinstall : L.BtnInstallBinstall;
    public bool CanCheckAppUpdate => !IsCheckingAppUpdate && !IsDownloadingAppUpdate;
    public bool CanDownloadAndRestartUpdate => HasAppUpdateAvailable && !IsCheckingAppUpdate && !IsDownloadingAppUpdate;

    public bool IsSectionDashboard => ActiveSection == "dashboard";
    public bool IsSectionRuntimes => ActiveSection == "runtimes";
    public bool IsSectionTools => ActiveSection == "tools";
    public bool IsSectionApps => ActiveSection == "apps";
    public bool IsSectionInstalled => ActiveSection == "installed";
    public bool IsSectionUpdates => ActiveSection == "updates";
    public bool IsSectionInstalledOrUpdates => IsSectionInstalled || IsSectionUpdates;
    public bool IsSectionSearch => ActiveSection == "search";
    public bool IsSectionPath => ActiveSection == "path";
    public bool IsSectionLogs => ActiveSection == "logs";
    public bool IsSectionSettings => ActiveSection == "settings";

    public bool IsLogLvlAll => LogLevelFilter == "all";
    public bool IsLogLvlInfo => LogLevelFilter == "info";
    public bool IsLogLvlOk => LogLevelFilter == "ok";
    public bool IsLogLvlWarn => LogLevelFilter == "warn";
    public bool IsLogLvlError => LogLevelFilter == "error";
    public bool IsLogLvlCmd => LogLevelFilter == "cmd";

    public bool IsToolsSubAll => ToolsSubFilter == "all";
    public bool IsToolsSubCli => ToolsSubFilter == "cli";
    public bool IsToolsSubPkgMgr => ToolsSubFilter == "pkgmgr";

    public bool ShowInspectorPane => IsInspectorOpen && (IsSectionRuntimes || IsSectionTools || IsSectionApps || IsSectionInstalled || IsSectionUpdates || IsSectionSearch);
    public bool HasSelectedRuntimePackage => IsSectionRuntimes && SelectedRuntimePackage is not null;
    public bool HasSelectedToolItem => IsSectionTools && SelectedToolItem is not null;
    public bool HasSelectedEssentialItem => IsSectionApps && SelectedEssentialItem is not null;
    public bool HasSelectedInstalledItem => IsSectionInstalledOrUpdates && SelectedInstalledItem is not null;
    public bool HasSelectedSearchItem => IsSectionSearch && SelectedSearchItem is not null;
    public bool ShowInspectorAppMetadata => HasSelectedEssentialItem || HasSelectedInstalledItem || HasSelectedSearchItem;
    public bool InspectorHasEmptySelection => ShowInspectorPane &&
        !HasSelectedRuntimePackage && !HasSelectedToolItem && !HasSelectedEssentialItem && !HasSelectedInstalledItem && !HasSelectedSearchItem;

    public string InspectorToggleLabel => IsInspectorOpen
        ? (L.IsIndonesian ? "Tutup Inspektor" : "Hide Inspector")
        : (L.IsIndonesian ? "Buka Inspektor" : "Show Inspector");

    public string ActiveRuntimesRatioText => $"{CountActiveRuntimes} / {CountAllPackages}";
    public string InstalledPkgMgrRatioText => $"{CountInstalledPkgMgrs} / {CountPkgMgrs}";
    public string PathHealthSummary => UserPathIssueCount > 0
        ? (L.IsIndonesian ? $"{CountUserPaths} entri ({UserPathIssueCount} perlu cek)" : $"{CountUserPaths} entries ({UserPathIssueCount} issues)")
        : (L.IsIndonesian ? $"{CountUserPaths} entri (Sehat)" : $"{CountUserPaths} entries (Healthy)");

    public string ActiveBreadcrumb => ActiveSection switch
    {
        "dashboard" => L.RailDashboard,
        "runtimes" => RuntimeCategory switch
        {
            "core" => $"{L.RailRuntimes} / {L.NavCoreRuntimes}",
            "stack" => $"{L.RailRuntimes} / {L.NavDevStack}",
            _ => $"{L.RailRuntimes} / All",
        },
        "tools" => ToolsSubFilter switch
        {
            "cli" => $"{L.RailTools} / {L.NavCliSdkTools}",
            "pkgmgr" => $"{L.RailTools} / {L.NavPackageManagers}",
            _ => $"{L.RailTools} / All",
        },
        "apps" => EssentialCategory switch
        {
            "browsers" => $"{L.RailWinApps} / {L.NavBrowsers}",
            "utilities" => $"{L.RailWinApps} / {L.NavUtilities}",
            "editors" => $"{L.RailWinApps} / {L.NavEditors}",
            "office" => $"{L.RailWinApps} / {L.NavOffice}",
            "chat" => $"{L.RailWinApps} / {L.NavChat}",
            "downloaders" => $"{L.RailWinApps} / {L.NavDownloaders}",
            _ => $"{L.RailWinApps} / All",
        },
        "installed" => InstalledOriginTab switch
        {
            "windows" => $"{L.RailInstalled} / {L.TabWindowsBuiltIn} ({CountWindowsBuiltInApps})",
            "all" => $"{L.RailInstalled} / {L.TabAllInstalled} ({CountInstalledTotal})",
            _ => $"{L.RailInstalled} / {L.TabUserApps} ({CountUserInstalledApps})",
        },
        "updates" => $"{L.RailUpdates} ({CountUpdatesAvailable})",
        "search" => L.NavPackageSearch,
        "path" => L.NavUserPath,
        "logs" => L.RailLogs,
        "settings" => L.RailConfigs,
        _ => L.AppTitle,
    };

    public string ActiveViewTitle => ActiveSection switch
    {
        "dashboard" => L.DashboardTitle,
        "runtimes" => L.RuntimeHeaderTitle,
        "tools" => ToolsSubFilter == "pkgmgr" ? L.PkgMgrHeaderTitle : L.CliToolsHeaderTitle,
        "apps" => L.EssentialsHeaderTitle,
        "installed" => L.InstalledAppsHeaderTitle,
        "updates" => L.InstalledHeaderTitle,
        "search" => L.SearchHeaderTitle,
        "path" => L.PathInspectorTitle,
        "logs" => L.LogsTitle,
        "settings" => L.ConfigsTitle,
        _ => L.RuntimeHeaderTitle,
    };

    public string ActiveViewSubtitle => ActiveSection switch
    {
        "dashboard" => L.DashboardSubtitle,
        "runtimes" => L.RuntimeHeaderSubtitle,
        "tools" => ToolsSubFilter == "pkgmgr" ? L.PkgMgrHeaderSubtitle : L.CliToolsHeaderSubtitle,
        "apps" => L.EssentialsHeaderSubtitle,
        "installed" => L.InstalledAppsHeaderSubtitle,
        "updates" => L.InstalledHeaderSubtitle,
        "search" => L.SearchHeaderSubtitle,
        "path" => L.PathInspectorSubtitle,
        "logs" => L.LogsSubtitle,
        "settings" => L.ConfigsSubtitle,
        _ => L.RuntimeHeaderSubtitle,
    };
    public string WingetStatusLabel => IsWingetAvailable
        ? (string.IsNullOrEmpty(WingetVersionText) ? L.WingetReady : $"{L.WingetReady} ({WingetVersionText})")
        : L.WingetMissing;
    public string AdminStatusLabel => IsAdmin ? L.AdminElevated : L.AdminStandard;

    public bool HasBatchSelection => BatchSelectedCount > 0;
    public string BatchInstallButtonText => $"{L.BtnInstallSelected} ({BatchSelectedCount})";

    public bool HasUpdateSelection => UpdateSelectedCount > 0;
    public string UpdateSelectedButtonText => $"{L.BtnUpdateSelected} ({UpdateSelectedCount})";
    public bool ShowUpdateSelectAllCheckbox => IsSectionUpdates && FilteredInstalledApps.Any(x => x.CanSelectForUpdate);
    public bool CanRunPrimaryUpdate => HasUpdateSelection || CanUpdateAll;
    public bool ShowPrimaryUpdateAction => IsSectionUpdates && CanRunPrimaryUpdate;
    public bool ShowClearUpdateSelection => IsSectionUpdates && HasUpdateSelection;
    public string InstalledSectionSearchPlaceholder => IsSectionInstalled ? L.SearchInstalledPlaceholder : L.SearchAppsPlaceholder;
    public string PrimaryUpdateActionButtonText => HasUpdateSelection ? UpdateSelectedButtonText : UpdateAllButtonText;

    public string UpdatesSubTabText => $"{L.TabUpdatesOnly} ({CountUpdatesAvailable})";
    public string AllInstalledSubTabText => $"{L.TabAllInstalled} ({CountInstalledTotal})";
    public string UserAppsSubTabText => $"{L.TabUserApps} ({CountUserInstalledApps})";
    public string WindowsBuiltInSubTabText => $"{L.TabWindowsBuiltIn} ({CountWindowsBuiltInApps})";
    public string IgnoredSubTabText => $"{L.TabIgnoredPinned} ({CountIgnoredOnly})";

    public bool IsInstalledSubUpdates => InstalledSubTab == "updates";
    public bool IsInstalledSubIgnored => InstalledSubTab == "ignored";

    public bool IsInstalledOriginUser => InstalledOriginTab == "user";
    public bool IsInstalledOriginWindows => InstalledOriginTab == "windows";
    public bool IsInstalledOriginAll => InstalledOriginTab == "all";

    public bool IsMgrFilterAll => InstalledManagerFilter == "all";
    public bool IsMgrFilterWinget => InstalledManagerFilter == "winget";
    public bool IsMgrFilterScoop => InstalledManagerFilter == "scoop";
    public bool IsMgrFilterChoco => InstalledManagerFilter == "choco";
    public bool IsMgrFilterNpm => InstalledManagerFilter == "npm";
    public bool IsMgrFilterPnpm => InstalledManagerFilter == "pnpm";
    public bool IsMgrFilterBun => InstalledManagerFilter == "bun";
    public bool IsMgrFilterUv => InstalledManagerFilter == "uv";
    public bool IsMgrFilterPip => InstalledManagerFilter == "pip";
    public bool IsMgrFilterCargo => InstalledManagerFilter == "cargo";
    public bool IsMgrFilterDotnet => InstalledManagerFilter == "dotnet";
    public bool IsMgrFilterPSGallery => InstalledManagerFilter == "psgallery";

    public bool CanUpdateAll => !IsBusy && CountUpdatesAvailable > 0;
    public string UpdateAllButtonText => $"{L.BtnUpdateAll} ({CountUpdatesAvailable})";
    public bool ShowEmptyInstalledMessage => IsSectionInstalledOrUpdates && FilteredInstalledApps.Count == 0;

    public bool IsSearchSrcAll => UnifiedSearchSourceFilter == "all";
    public bool IsSearchSrcWinget => UnifiedSearchSourceFilter == "winget";
    public bool IsSearchSrcScoop => UnifiedSearchSourceFilter == "scoop";
    public bool IsSearchSrcChoco => UnifiedSearchSourceFilter == "choco";
    public bool IsSearchSrcJs => UnifiedSearchSourceFilter == "js";
    public bool IsSearchSrcPy => UnifiedSearchSourceFilter == "py";
    public bool IsSearchSrcCargo => UnifiedSearchSourceFilter == "cargo";
    public bool IsSearchSrcDotnet => UnifiedSearchSourceFilter == "dotnet";
    public bool IsSearchSrcPSGallery => UnifiedSearchSourceFilter == "psgallery";

    public bool IsNotSearchingUnified => !IsSearchingUnified;
    public bool ShowSearchEmptyPrompt => ShowPackageSearchView && !HasUnifiedSearchStarted && FilteredSearchResults.Count == 0;
    public bool ShowSearchNoResults => ShowPackageSearchView && HasUnifiedSearchStarted && !IsSearchingUnified && FilteredSearchResults.Count == 0;

    public string DetailsTitleDisplay => SelectedPackageDetails?.Name ?? L.DetailsTitle;
    public string DetailsIdSourceDisplay => SelectedPackageDetails is null
        ? string.Empty
        : $"{SelectedPackageDetails.Id}  ·  {SelectedPackageDetails.Manager.ToUpperInvariant()} ({SelectedPackageDetails.Source})";
    public string DetailsVersionDisplay
    {
        get
        {
            if (SelectedPackageDetails is null) return string.Empty;
            var clean = WingetService.CleanInstalledVersion(SelectedPackageDetails.Version);
            if (!string.IsNullOrEmpty(clean)) return $"v{clean}";
            return string.Equals(SelectedPackageDetails.Source, "msstore", StringComparison.OrdinalIgnoreCase)
                ? "Store"
                : "latest";
        }
    }
    public string DetailsPublisherDisplay => SelectedPackageDetails is null
        ? string.Empty
        : (!string.IsNullOrEmpty(SelectedPackageDetails.Publisher) ? SelectedPackageDetails.Publisher : SelectedPackageDetails.Author);
    public string DetailsLicenseDisplay => SelectedPackageDetails?.License ?? string.Empty;
    public string DetailsInstallerDisplay => SelectedPackageDetails is null
        ? string.Empty
        : (SelectedPackageDetails.InstallerSize > 0
            ? $"{SelectedPackageDetails.InstallerType} ({SizeProbeService.FormatBytes(SelectedPackageDetails.InstallerSize)})"
            : SelectedPackageDetails.InstallerType);
    public string DetailsTagsDisplay => SelectedPackageDetails is { Tags.Count: > 0 }
        ? string.Join(", ", SelectedPackageDetails.Tags.Take(10))
        : string.Empty;
    public bool HasDetailsTags => !string.IsNullOrEmpty(DetailsTagsDisplay);
    public bool HasDetailsHomepage => !string.IsNullOrWhiteSpace(SelectedPackageDetails?.Homepage);
    public bool ShowDetailsBody => !IsDetailsLoading && SelectedPackageDetails is not null;
    public bool HasDetailsIconBitmap => DetailsIconBitmap is not null;
    public bool ShowDetailsIconFallback => DetailsIconBitmap is null;
    public string DetailsIconMonogram => IconDatabaseService.BuildMonogram(SelectedPackageDetails?.Name, SelectedPackageDetails?.Id);

    public bool IsRuntimesTab => PrimaryTab == "runtimes";
    public bool IsEssentialsTab => PrimaryTab == "essentials";

    public bool IsRtAll => RuntimeCategory == "all";
    public bool IsRtCore => RuntimeCategory == "core";
    public bool IsRtStack => RuntimeCategory == "stack";
    public bool IsRtTools => RuntimeCategory == "tools";
    public bool IsRtPkgMgr => RuntimeCategory == "pkgmgr";
    public bool IsRtPath => RuntimeCategory == "path";

    public bool IsEsAll => EssentialCategory == "all";
    public bool IsEsBrowsers => EssentialCategory == "browsers";
    public bool IsEsUtilities => EssentialCategory == "utilities";
    public bool IsEsEditors => EssentialCategory == "editors";
    public bool IsEsOffice => EssentialCategory == "office";
    public bool IsEsChat => EssentialCategory == "chat";
    public bool IsEsDownloaders => EssentialCategory == "downloaders";
    public bool IsEsInstalled => EssentialCategory == "installed";
    public bool IsEsSearch => EssentialCategory == "search";

    public bool ShowRuntimePackageList => IsRuntimesTab && (IsRtAll || IsRtCore || IsRtStack);
    public bool ShowCliToolsList => IsRuntimesTab && IsRtTools;
    public bool ShowPkgMgrList => IsRuntimesTab && IsRtPkgMgr;
    public bool ShowUserPathInspector => IsRuntimesTab && IsRtPath;

    public bool ShowEssentialAppList => IsEssentialsTab && !IsEsInstalled && !IsEsSearch;
    public bool ShowInstalledUpdatesView => IsEssentialsTab && IsEsInstalled;
    public bool ShowPackageSearchView => IsEssentialsTab && IsEsSearch;

    public bool ShowTerminalBody => !IsTerminalCollapsed;
    public string TerminalToggleGlyph => IsTerminalCollapsed ? "▲" : "▼";
    public string MaximizeGlyph => IsWindowMaximized ? "❐" : "□";
    public string SearchBoxWatermark => IsRuntimesTab ? L.SearchRuntimesPlaceholder : L.SearchAppsPlaceholder;

    public MainWindowViewModel()
    {
        _appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        ConfigDirPath = Path.Combine(_appDir, "data");

        _settings = SettingsService.Load();
        OutputDirPath = _settings.BaseDir;
        _closeToTray = !string.Equals(_settings.CloseAction, "quit", StringComparison.OrdinalIgnoreCase);
        _autoCheckUpdates = _settings.AutoCheckUpdates;
        var savedMinutes = _settings.EffectiveAutoCheckMinutes();
        _selectedAutoCheckInterval = AutoCheckIntervalOptions.FirstOrDefault(o => o.Minutes == savedMinutes)
            ?? AutoCheckIntervalOptions.First(o => o.Minutes == 360);
        CargoBuildJobsOptions = BuildCargoBuildJobsOptions(_settings.CargoBuildJobs);
        _selectedCargoBuildJobs = CargoBuildJobsOptions.FirstOrDefault(o => o.Jobs == _settings.CargoBuildJobs)
            ?? CargoBuildJobsOptions[0];
        _cargoPreferBinstall = _settings.CargoPreferBinstall;
        _cargoLowPriority = _settings.CargoLowPriority;
        L.SetLanguage(_settings.Language);
        if (_settings.LastCheckUnix > 0)
        {
            LastLtsCheck = DateTimeOffset.FromUnixTimeSeconds(_settings.LastCheckUnix).ToLocalTime().ToString("HH:mm:ss");
        }

        _sizeCachePath = SizeProbeService.DefaultSizeCachePath();
        _urlSizes = new ConcurrentDictionary<string, long>(SizeProbeService.LoadSizeCache(_sizeCachePath), StringComparer.Ordinal);
        _iconCachePath = IconDatabaseService.DefaultCachePath();
        if (File.Exists(_iconCachePath))
        {
            try
            {
                IconDatabaseService.Default.LoadFromFile(_iconCachePath);
            }
            catch (Exception ex)
            {
                AppendLog("WARN", $"Failed loading cached icons: {ex.Message}", $"Gagal memuat cache ikon: {ex.Message}");
            }
        }

        IsAdmin = ToolsService.IsProcessElevated();
        RefreshWingetAcceleratorStatus();
        RefreshCargoBinstallStatus();
        AppUpdateStatusText = L.IsIndonesian
            ? $"UniDevUI {DisplayVersion} siap"
            : $"UniDevUI {DisplayVersion} ready";

        LoadConfigurations(initialLoad: true);
        FireAndForget(() => RefreshRuntimeDashboardAsync(probeSizes: true), "Startup runtime refresh");
        FireAndForget(() => RefreshWindowsAppsCatalogAsync(syncIcons: true), "Startup catalog scan");
        if (AutoCheckUpdates)
        {
            FireAndForget(() => CheckAppUpdateInternalAsync(silent: true), "Startup update check");
        }
        RestartBackgroundUpdateScheduler();
    }

    public bool InitialWindowMaximized => _settings.WindowMaximized;
    public double InitialWindowWidth => _settings.WindowWidth;
    public double InitialWindowHeight => _settings.WindowHeight;

    public void SaveWindowState(bool isMaximized, double normalWidth, double normalHeight)
    {
        _settings.WindowMaximized = isMaximized;
        if (normalWidth >= 1000 && normalHeight >= 620)
        {
            _settings.WindowWidth = Math.Round(normalWidth);
            _settings.WindowHeight = Math.Round(normalHeight);
        }
        SettingsService.Save(_settings);
    }

    partial void OnActiveSectionChanged(string value)
    {
        SearchQuery = string.Empty;
        NotifyTabAndFilterProperties();
        ApplyFilter();
        TriggerInspectorDetailsForActiveSelection();
    }

    partial void OnToolsSubFilterChanged(string value)
    {
        NotifyTabAndFilterProperties();
        ApplyFilter();
    }

    partial void OnIsInspectorOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowInspectorPane));
        OnPropertyChanged(nameof(InspectorToggleLabel));
        NotifyInspectorVisibility();
    }

    partial void OnSelectedRuntimePackageChanged(RuntimePackageItemViewModel? value)
    {
        if (value is not null) _lastSelectedRuntimeId = value.Id;
        NotifyInspectorVisibility();
    }

    partial void OnSelectedToolItemChanged(ToolItemViewModel? value)
    {
        if (value is not null) _lastSelectedToolId = value.Id;
        NotifyInspectorVisibility();
    }

    partial void OnSelectedEssentialItemChanged(EssentialAppItemViewModel? value)
    {
        if (value is not null) _lastSelectedEssentialId = value.Id;
        NotifyInspectorVisibility();
        if (IsSectionApps && value is not null)
        {
            _ = LoadInspectorDetailsAsync(PackageManagerHubService.ManagerWinget, value.WingetId, value.Name, value.Source);
        }
    }

    partial void OnSelectedInstalledItemChanged(InstalledAppItemViewModel? value)
    {
        if (value is not null) _lastSelectedInstalledKey = $"{value.Manager}:{value.Id}";
        NotifyInspectorVisibility();
        if (IsSectionInstalledOrUpdates && value is not null)
        {
            _ = LoadInspectorDetailsAsync(value.Manager, value.Id, value.Name, value.Source);
        }
    }

    partial void OnSelectedSearchItemChanged(SearchResultItemViewModel? value)
    {
        if (value is not null) _lastSelectedSearchKey = $"{value.Manager}:{value.Id}";
        NotifyInspectorVisibility();
        if (IsSectionSearch && value is not null)
        {
            _ = LoadInspectorDetailsAsync(value.Manager, value.Id, value.Name, value.Source);
        }
    }

    partial void OnPrimaryTabChanged(string value)
    {
        SearchQuery = string.Empty;
        NotifyTabAndFilterProperties();
        ApplyFilter();
    }

    partial void OnRuntimeCategoryChanged(string value)
    {
        NotifyTabAndFilterProperties();
        ApplyFilter();
    }

    partial void OnEssentialCategoryChanged(string value)
    {
        NotifyTabAndFilterProperties();
        ApplyFilter();
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    partial void OnInstalledSubTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsInstalledSubUpdates));
        OnPropertyChanged(nameof(IsInstalledSubIgnored));
        ApplyFilter();
    }

    partial void OnInstalledOriginTabChanged(string value)
    {
        OnPropertyChanged(nameof(IsInstalledOriginUser));
        OnPropertyChanged(nameof(IsInstalledOriginWindows));
        OnPropertyChanged(nameof(IsInstalledOriginAll));
        OnPropertyChanged(nameof(ActiveBreadcrumb));
        ApplyFilter();
    }

    partial void OnInstalledManagerFilterChanged(string value)
    {
        OnPropertyChanged(nameof(IsMgrFilterAll));
        OnPropertyChanged(nameof(IsMgrFilterWinget));
        OnPropertyChanged(nameof(IsMgrFilterScoop));
        OnPropertyChanged(nameof(IsMgrFilterChoco));
        OnPropertyChanged(nameof(IsMgrFilterNpm));
        OnPropertyChanged(nameof(IsMgrFilterPnpm));
        OnPropertyChanged(nameof(IsMgrFilterBun));
        OnPropertyChanged(nameof(IsMgrFilterUv));
        OnPropertyChanged(nameof(IsMgrFilterPip));
        OnPropertyChanged(nameof(IsMgrFilterCargo));
        OnPropertyChanged(nameof(IsMgrFilterDotnet));
        OnPropertyChanged(nameof(IsMgrFilterPSGallery));
        ApplyFilter();
    }

    partial void OnUnifiedSearchSourceFilterChanged(string value)
    {
        OnPropertyChanged(nameof(IsSearchSrcAll));
        OnPropertyChanged(nameof(IsSearchSrcWinget));
        OnPropertyChanged(nameof(IsSearchSrcScoop));
        OnPropertyChanged(nameof(IsSearchSrcChoco));
        OnPropertyChanged(nameof(IsSearchSrcJs));
        OnPropertyChanged(nameof(IsSearchSrcPy));
        OnPropertyChanged(nameof(IsSearchSrcCargo));
        OnPropertyChanged(nameof(IsSearchSrcDotnet));
        OnPropertyChanged(nameof(IsSearchSrcPSGallery));
        ApplyFilter();
    }

    partial void OnUnifiedSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasUnifiedSearchQuery));
        if (string.IsNullOrWhiteSpace(value))
        {
            Interlocked.Increment(ref _searchToken);
            _searchCts?.Cancel();
            IsSearchingUnified = false;
            HasUnifiedSearchStarted = false;
            UnifiedSearchStatusText = string.Empty;
            _allSearchResults.Clear();
            ApplyFilter();
        }
    }

    partial void OnCloseToTrayChanged(bool value)
    {
        _settings.CloseAction = value ? "tray" : "quit";
        SettingsService.Save(_settings);
    }

    partial void OnAutoCheckUpdatesChanged(bool value)
    {
        _settings.AutoCheckUpdates = value;
        SettingsService.Save(_settings);
        RestartBackgroundUpdateScheduler();
    }

    partial void OnSelectedAutoCheckIntervalChanged(AutoCheckIntervalOption? value)
    {
        if (value is null) return;
        _settings.AutoCheckIntervalMinutes = value.Minutes;
        _settings.AutoCheckIntervalHours = Math.Max(0, value.Minutes / 60);
        SettingsService.Save(_settings);
        RestartBackgroundUpdateScheduler();
    }

    partial void OnSelectedCargoBuildJobsChanged(CargoBuildJobsOption? value)
    {
        if (value is null) return;
        _settings.CargoBuildJobs = value.Jobs;
        SettingsService.Save(_settings);
    }

    partial void OnCargoPreferBinstallChanged(bool value)
    {
        _settings.CargoPreferBinstall = value;
        SettingsService.Save(_settings);
    }

    partial void OnCargoLowPriorityChanged(bool value)
    {
        _settings.CargoLowPriority = value;
        SettingsService.Save(_settings);
    }

    partial void OnIsCargoBinstallInstalledChanged(bool value)
    {
        OnPropertyChanged(nameof(CargoBinstallStatusText));
        OnPropertyChanged(nameof(CargoBinstallButtonText));
    }

    partial void OnLogSearchQueryChanged(string value) => RebuildFilteredLogs();

    partial void OnLogLevelFilterChanged(string value)
    {
        OnPropertyChanged(nameof(IsLogLvlAll));
        OnPropertyChanged(nameof(IsLogLvlInfo));
        OnPropertyChanged(nameof(IsLogLvlOk));
        OnPropertyChanged(nameof(IsLogLvlWarn));
        OnPropertyChanged(nameof(IsLogLvlError));
        OnPropertyChanged(nameof(IsLogLvlCmd));
        RebuildFilteredLogs();
    }

    partial void OnIsWingetAcceleratedChanged(bool value)
    {
        OnPropertyChanged(nameof(WingetAcceleratorStatusText));
        OnPropertyChanged(nameof(WingetAcceleratorButtonText));
    }

    partial void OnIsCheckingAppUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(CanCheckAppUpdate));
        OnPropertyChanged(nameof(CanDownloadAndRestartUpdate));
    }

    partial void OnIsDownloadingAppUpdateChanged(bool value)
    {
        OnPropertyChanged(nameof(CanCheckAppUpdate));
        OnPropertyChanged(nameof(CanDownloadAndRestartUpdate));
    }

    partial void OnHasAppUpdateAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(CanDownloadAndRestartUpdate));
        NotifyTrayUpdateStatus(forceDesktopNotify: false);
    }

    partial void OnIsSearchingUnifiedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotSearchingUnified));
        OnPropertyChanged(nameof(ShowSearchEmptyPrompt));
        OnPropertyChanged(nameof(ShowSearchNoResults));
    }

    partial void OnIsTerminalCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowTerminalBody));
        OnPropertyChanged(nameof(TerminalToggleGlyph));
    }

    partial void OnIsWindowMaximizedChanged(bool value)
    {
        OnPropertyChanged(nameof(MaximizeGlyph));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotBusy));
        OnPropertyChanged(nameof(CanCleanUserPath));
        OnPropertyChanged(nameof(CanRestorePreviousPath));
        OnPropertyChanged(nameof(CanUpdateAll));
        OnPropertyChanged(nameof(CanRunPrimaryUpdate));
        foreach (var item in _allPackageItems) item.UpdateBusyState(value);
        foreach (var item in _allToolItems) item.UpdateBusyState(value);
        var isFiltered = !string.IsNullOrWhiteSpace(SearchQuery);
        foreach (var item in _allUserPathItems) item.UpdateBusyState(value, isFiltered);
        foreach (var item in _allEssentialItems) item.UpdateBusyState(value);
        foreach (var item in _allInstalledItems) item.UpdateBusyState(value);
        foreach (var item in _allSearchResults) item.UpdateBusyState(value);
    }

    partial void OnUserPathIssueCountChanged(int value)
    {
        OnPropertyChanged(nameof(PathHealthSummary));
    }

    partial void OnUserPathCleanableCountChanged(int value)
    {
        OnPropertyChanged(nameof(CanCleanUserPath));
        OnPropertyChanged(nameof(CleanUserPathButtonText));
    }

    partial void OnBatchSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasBatchSelection));
        OnPropertyChanged(nameof(BatchInstallButtonText));
    }

    partial void OnUpdateSelectedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasUpdateSelection));
        OnPropertyChanged(nameof(UpdateSelectedButtonText));
        OnPropertyChanged(nameof(PrimaryUpdateActionButtonText));
        OnPropertyChanged(nameof(CanRunPrimaryUpdate));
        OnPropertyChanged(nameof(ShowPrimaryUpdateAction));
        OnPropertyChanged(nameof(ShowClearUpdateSelection));
    }

    partial void OnCountUpdatesAvailableChanged(int value)
    {
        OnPropertyChanged(nameof(HasUpdatesAvailable));
        OnPropertyChanged(nameof(UpdatesSubTabText));
        OnPropertyChanged(nameof(CanUpdateAll));
        OnPropertyChanged(nameof(CanRunPrimaryUpdate));
        OnPropertyChanged(nameof(ShowPrimaryUpdateAction));
        OnPropertyChanged(nameof(UpdateAllButtonText));
        OnPropertyChanged(nameof(PrimaryUpdateActionButtonText));
        OnPropertyChanged(nameof(ActiveBreadcrumb));
        NotifyTrayUpdateStatus(forceDesktopNotify: false);
    }

    partial void OnCountInstalledTotalChanged(int value)
    {
        OnPropertyChanged(nameof(AllInstalledSubTabText));
        OnPropertyChanged(nameof(ActiveBreadcrumb));
    }

    partial void OnCountUserInstalledAppsChanged(int value)
    {
        OnPropertyChanged(nameof(UserAppsSubTabText));
        OnPropertyChanged(nameof(ActiveBreadcrumb));
    }

    partial void OnCountWindowsBuiltInAppsChanged(int value)
    {
        OnPropertyChanged(nameof(WindowsBuiltInSubTabText));
        OnPropertyChanged(nameof(ActiveBreadcrumb));
    }

    partial void OnCountIgnoredOnlyChanged(int value) => OnPropertyChanged(nameof(IgnoredSubTabText));

    partial void OnIsWingetAvailableChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowInstallWingetButton));
        OnPropertyChanged(nameof(WingetStatusLabel));
    }

    partial void OnWingetVersionTextChanged(string value) => OnPropertyChanged(nameof(WingetStatusLabel));

    partial void OnIsAdminChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowRestartAdminButton));
        OnPropertyChanged(nameof(ShowEssentialsRestartAdmin));
        OnPropertyChanged(nameof(AdminStatusLabel));
    }

    partial void OnDetailsIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasDetailsIconBitmap));
        OnPropertyChanged(nameof(ShowDetailsIconFallback));
    }

    partial void OnSelectedPackageDetailsChanged(PackageDetails? value)
    {
        OnPropertyChanged(nameof(DetailsTitleDisplay));
        OnPropertyChanged(nameof(DetailsIdSourceDisplay));
        OnPropertyChanged(nameof(DetailsVersionDisplay));
        OnPropertyChanged(nameof(DetailsPublisherDisplay));
        OnPropertyChanged(nameof(DetailsLicenseDisplay));
        OnPropertyChanged(nameof(DetailsInstallerDisplay));
        OnPropertyChanged(nameof(DetailsTagsDisplay));
        OnPropertyChanged(nameof(HasDetailsTags));
        OnPropertyChanged(nameof(HasDetailsHomepage));
        OnPropertyChanged(nameof(ShowDetailsBody));
        OnPropertyChanged(nameof(DetailsIconMonogram));

        var seq = Interlocked.Increment(ref _detailsIconSeq);
        DetailsIconBitmap = null;
        if (value is null)
        {
            return;
        }

        var url = !string.IsNullOrWhiteSpace(value.IconUrl)
            ? value.IconUrl
            : IconDatabaseService.Default.Lookup(value.Manager, value.Id, value.Name).Icon;

        var allowSys = IsSectionInstalledOrUpdates ||
                       (IsSectionApps && SelectedEssentialItem?.Installed == true) ||
                       (IsSectionSearch && SelectedSearchItem?.Installed == true);

        _ = LoadDetailsIconAsync(value.Manager, value.Id, value.Name, url, value.Homepage, allowSys, seq);
    }

    private async Task LoadDetailsIconAsync(string manager, string id, string name, string url, string homepage, bool allowSystemIcon, int seq)
    {
        try
        {
            var bmp = await AppIconCacheService.Default
                .GetPackageIconAsync(manager, id, name, url, homepageUrl: homepage, allowSystemIcon: allowSystemIcon)
                .ConfigureAwait(false);
            if (bmp is not null && Volatile.Read(ref _detailsIconSeq) == seq)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (Volatile.Read(ref _detailsIconSeq) == seq)
                    {
                        DetailsIconBitmap = bmp;
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppendLog("WARN", $"Icon load failed ({id}): {ex.Message}", $"Gagal memuat ikon ({id}): {ex.Message}");
        }
    }

    partial void OnIsDetailsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowDetailsBody));

    [RelayCommand]
    private void SelectSection(string section)
    {
        var norm = (section ?? "runtimes").Trim().ToLowerInvariant();
        switch (norm)
        {
            case "dashboard":
                ActiveSection = "dashboard";
                break;
            case "runtimes":
                PrimaryTab = "runtimes";
                if (RuntimeCategory is "tools" or "pkgmgr" or "path")
                {
                    RuntimeCategory = "all";
                }
                ActiveSection = "runtimes";
                break;
            case "tools":
                PrimaryTab = "runtimes";
                RuntimeCategory = ToolsSubFilter == "pkgmgr" ? "pkgmgr" : "tools";
                ActiveSection = "tools";
                break;
            case "apps":
                PrimaryTab = "essentials";
                if (EssentialCategory is "installed" or "search")
                {
                    EssentialCategory = "all";
                }
                ActiveSection = "apps";
                break;
            case "installed":
                PrimaryTab = "essentials";
                EssentialCategory = "installed";
                ActiveSection = "installed";
                break;
            case "updates":
                PrimaryTab = "essentials";
                EssentialCategory = "installed";
                if (InstalledSubTab == "all")
                {
                    InstalledSubTab = "updates";
                }
                ActiveSection = "updates";
                break;
            case "search":
                PrimaryTab = "essentials";
                EssentialCategory = "search";
                ActiveSection = "search";
                break;
            case "path":
                PrimaryTab = "runtimes";
                RuntimeCategory = "path";
                ActiveSection = "path";
                break;
            case "logs":
                ActiveSection = "logs";
                RebuildFilteredLogs();
                break;
            case "settings":
                ActiveSection = "settings";
                break;
        }
    }

    [RelayCommand]
    private void SelectToolsSubFilter(string filter)
    {
        var norm = (filter ?? "all").Trim().ToLowerInvariant();
        ToolsSubFilter = norm is "cli" or "pkgmgr" ? norm : "all";
    }

    [RelayCommand]
    private void ToggleInspector() => IsInspectorOpen = !IsInspectorOpen;

    [RelayCommand]
    private void SelectPrimaryTab(string tab) => SelectSection(tab == "essentials" ? "apps" : "runtimes");

    [RelayCommand]
    private void SelectRuntimeCategory(string category)
    {
        RuntimeCategory = category;
        if (category == "path") ActiveSection = "path";
        else if (category is "tools" or "pkgmgr")
        {
            ToolsSubFilter = category == "pkgmgr" ? "pkgmgr" : "cli";
            ActiveSection = "tools";
        }
        else ActiveSection = "runtimes";
    }

    [RelayCommand]
    private void SelectEssentialCategory(string category)
    {
        EssentialCategory = category;
        if (category == "installed") ActiveSection = "installed";
        else if (category == "search") ActiveSection = "search";
        else ActiveSection = "apps";
    }

    [RelayCommand]
    private void SelectInstalledSubTab(string tab) => InstalledSubTab = tab;

    [RelayCommand]
    private void SelectInstalledOriginTab(string tab)
    {
        var norm = (tab ?? "user").Trim().ToLowerInvariant();
        InstalledOriginTab = norm is "windows" or "all" ? norm : "user";
    }

    [RelayCommand]
    private void SelectInstalledManagerFilter(string mgr) => InstalledManagerFilter = mgr;

    [RelayCommand]
    private void SelectSearchSourceFilter(string src) => UnifiedSearchSourceFilter = src;

    [RelayCommand]
    private void SetLanguage(string lang)
    {
        var norm = string.Equals(lang, "id", StringComparison.OrdinalIgnoreCase) ? "id" : "en";
        L.SetLanguage(norm);
        _settings.Language = norm;
        SettingsService.Save(_settings);

        foreach (var row in TerminalLogs) row.UpdateLanguage(norm);
        foreach (var item in _allPackageItems) item.RefreshLocalization();
        foreach (var item in _allToolItems) item.RefreshLocalization();
        foreach (var item in _allUserPathItems) item.RefreshLocalization();
        foreach (var item in _allEssentialItems) item.RefreshLocalization();
        foreach (var item in _allInstalledItems) item.RefreshLocalization();
        foreach (var item in _allSearchResults) item.RefreshLocalization();

        OnPropertyChanged(nameof(SearchBoxWatermark));
        OnPropertyChanged(nameof(CleanUserPathButtonText));
        OnPropertyChanged(nameof(WingetStatusLabel));
        OnPropertyChanged(nameof(AdminStatusLabel));
        OnPropertyChanged(nameof(BatchInstallButtonText));
        OnPropertyChanged(nameof(UpdateSelectedButtonText));
        OnPropertyChanged(nameof(PrimaryUpdateActionButtonText));
        OnPropertyChanged(nameof(UpdatesSubTabText));
        OnPropertyChanged(nameof(AllInstalledSubTabText));
        OnPropertyChanged(nameof(UserAppsSubTabText));
        OnPropertyChanged(nameof(WindowsBuiltInSubTabText));
        OnPropertyChanged(nameof(IgnoredSubTabText));
        OnPropertyChanged(nameof(InstalledSectionSearchPlaceholder));
        OnPropertyChanged(nameof(UpdateAllButtonText));
        OnPropertyChanged(nameof(ActiveViewTitle));
        OnPropertyChanged(nameof(ActiveViewSubtitle));
        OnPropertyChanged(nameof(ActiveBreadcrumb));
        OnPropertyChanged(nameof(InspectorToggleLabel));
        OnPropertyChanged(nameof(PathHealthSummary));
        OnPropertyChanged(nameof(QueueHeaderText));
        OnPropertyChanged(nameof(WingetAcceleratorStatusText));
        OnPropertyChanged(nameof(WingetAcceleratorButtonText));
        OnPropertyChanged(nameof(CargoBinstallStatusText));
        OnPropertyChanged(nameof(CargoBinstallButtonText));
        OnLanguageChanged?.Invoke();
    }

    [RelayCommand]
    private async Task ReloadConfigsAsync()
    {
        ToolsService.InvalidateStatusCache();
        RefreshWingetAcceleratorStatus();
        RefreshCargoBinstallStatus();
        LoadConfigurations(initialLoad: false);
        await Task.WhenAll(
            RefreshRuntimeDashboardAsync(probeSizes: true),
            RefreshWindowsAppsCatalogAsync(syncIcons: false));
    }

    [RelayCommand]
    private async Task RefreshWindowsAppsAsync()
    {
        ToolsService.InvalidateStatusCache();
        await RefreshWindowsAppsCatalogAsync(syncIcons: false);
        AppendLog("OK",
            $"Catalog refreshed ({_allEssentialItems.Count} curated apps, {_allInstalledItems.Count} installed entries across Winget & package managers).",
            $"Katalog diperbarui ({_allEssentialItems.Count} aplikasi pilihan, {_allInstalledItems.Count} entri terpasang di Winget & package managers).");
    }

    [RelayCommand]
    private async Task InstallWingetAsync()
    {
        if (!TryBeginTask(out var ct)) return;

        try
        {
            SetProgress("install", -1, "Installing Winget (App Installer)...");
            var cacheDir = Path.Combine(OutputDirPath, "_cache");
            await WingetService.InstallWingetAsync(
                cacheDir,
                AppendLog,
                ev => ReportProgress(ev, "App Installer (winget)"),
                ct).ConfigureAwait(false);

            AppendLog("OK", "Winget installed and ready.", "Winget berhasil dipasang dan siap digunakan.");
            await RefreshWindowsAppsCatalogAsync(syncIcons: false).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            AppendLog("WARN", "Winget installation cancelled.", "Pemasangan Winget dibatalkan.");
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", $"Failed installing Winget: {ex.Message}", $"Gagal memasang Winget: {ex.Message}");
        }
        finally
        {
            EndTask();
        }
    }

    [RelayCommand]
    private void RestartAsAdmin()
    {
        if (IsAdmin)
        {
            AppendLog("INFO", "UniDevUI is already running as Administrator.", "UniDevUI sudah berjalan sebagai Administrator.");
            return;
        }
        try
        {
            WingetService.RestartAsAdmin();
            RequestBeforeRestartRelease?.Invoke();
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            AppendLog("WARN", $"UAC elevation cancelled or failed: {ex.Message}", $"Permintaan UAC Admin dibatalkan atau gagal: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ConfirmRestartAsAdmin()
    {
        IsUacModalOpen = false;
        RestartAsAdmin();
    }

    [RelayCommand]
    private void DismissUacModal() => IsUacModalOpen = false;

    [RelayCommand]
    private void SelectLogLevelFilter(string level)
    {
        LogLevelFilter = string.IsNullOrWhiteSpace(level) ? "all" : level.Trim().ToLowerInvariant();
    }

    [RelayCommand]
    private void CopyLogs()
    {
        var text = string.Join(Environment.NewLine, FilteredLogs.Select(r => $"{r.Timestamp} [{r.Level}] {r.Message}"));
        CopyTextToClipboard?.Invoke(text);
        AppendLog("OK", $"Copied {FilteredLogs.Count} log lines to clipboard.", $"Menyalin {FilteredLogs.Count} baris log ke clipboard.");
    }

    [RelayCommand]
    private void OpenIgnoredConfig()
    {
        var path = IgnoredConfigService.EnsureConfig(_appDir);
        OpenExistingPath(path);
    }

    [RelayCommand]
    private void OpenPackagesConfig() => OpenExistingPath(PackagesConfigService.EnsureConfig(_appDir));

    [RelayCommand]
    private void OpenEssentialsConfig() => OpenExistingPath(EssentialsConfigService.EnsureConfig(_appDir));

    [RelayCommand]
    private void ClearBatchSelection()
    {
        _batchSelectedIds.Clear();
        foreach (var item in _allEssentialItems)
        {
            item.IsSelectedForBatch = false;
        }
        BatchSelectedCount = 0;
    }

    [RelayCommand]
    private async Task InstallSelectedEssentialsAsync()
    {
        var queue = _allEssentialItems
            .Where(e => e.IsSelectedForBatch && !e.Installed)
            .Select(e => (_allEssentials.FirstOrDefault(x => string.Equals(x.Id, e.Id, StringComparison.OrdinalIgnoreCase)), e.SelectedVersion ?? "latest", e.IconBitmap))
            .Where(pair => pair.Item1 is not null)
            .Select(pair => (App: pair.Item1!, Version: pair.Item2, Icon: pair.IconBitmap))
            .ToList();

        if (queue.Count == 0)
        {
            return;
        }

        var uacApp = queue.FirstOrDefault(x => x.App.RequiresUac).App;
        if (uacApp is not null && GuardRequiresAdmin(uacApp.Name, true))
        {
            return;
        }

        ClearBatchSelection();
        AppendLog("INFO",
            $"Queued batch installation for {queue.Count} Windows apps...",
            $"Menambahkan {queue.Count} aplikasi Windows ke antrian instalasi...");

        foreach (var (app, ver, icon) in queue)
        {
            var capturedApp = app;
            var capturedVer = ver;
            EnqueueOperation(
                $"winget:{capturedApp.WingetId}:install",
                capturedApp.Name,
                "Install",
                async (onProg, ct) =>
                {
                    await WingetService.RunEssentialActionAsync(
                        capturedApp,
                        "install",
                        capturedVer,
                        0,
                        AppendLog,
                        onProg,
                        ct).ConfigureAwait(false);
                    return "catalog";
                },
                iconBitmap: icon,
                iconManager: PackageManagerHubService.ManagerWinget,
                iconId: capturedApp.WingetId);
        }

        await Task.CompletedTask;
    }

    [RelayCommand]
    private void ClearUpdateSelection()
    {
        _suppressUpdateSelectionSync = true;
        try
        {
            _selectedUpdateKeys.Clear();
            foreach (var item in _allInstalledItems)
            {
                item.IsSelectedForUpdate = false;
            }
            UpdateSelectedCount = 0;
            IsAllVisibleUpdatesSelected = false;
        }
        finally
        {
            _suppressUpdateSelectionSync = false;
        }
    }

    [RelayCommand]
    private void ToggleSelectAllVisibleUpdates()
    {
        var selectable = FilteredInstalledApps.Where(i => i.CanSelectForUpdate).ToList();
        if (selectable.Count == 0)
        {
            IsAllVisibleUpdatesSelected = false;
            return;
        }

        var targetState = !IsAllVisibleUpdatesSelected;
        _suppressUpdateSelectionSync = true;
        try
        {
            foreach (var item in selectable)
            {
                item.IsSelectedForUpdate = targetState;
                if (targetState)
                {
                    _selectedUpdateKeys.Add(item.SelectionKey);
                }
                else
                {
                    _selectedUpdateKeys.Remove(item.SelectionKey);
                }
            }
        }
        finally
        {
            _suppressUpdateSelectionSync = false;
        }

        SyncUpdateSelectionFlags();
    }

    [RelayCommand]
    private Task RunPrimaryUpdateActionAsync() =>
        HasUpdateSelection ? UpdateSelectedInstalledAsync() : UpdateAllInstalledAsync();

    [RelayCommand]
    private async Task UpdateSelectedInstalledAsync()
    {
        var targets = _allInstalledItems
            .Where(i => i.IsSelectedForUpdate && i.CanSelectForUpdate)
            .Select(i => new UpdateTarget(i.Manager, i.Name, i.Id, i.Source, i.AvailableVer))
            .ToList();

        if (targets.Count == 0)
        {
            return;
        }

        if (!TryValidateTargetsForUac(targets))
        {
            return;
        }

        ClearUpdateSelection();
        EnqueueInstalledUpdates(targets);
        await Task.CompletedTask;
    }

    [RelayCommand]
    private async Task UpdateAllInstalledAsync()
    {
        var targets = _allInstalledItems
            .Where(i => !i.Ignored && i.HasUpdate && i.AllowUpdate)
            .Select(i => new UpdateTarget(i.Manager, i.Name, i.Id, i.Source, i.AvailableVer))
            .ToList();

        if (!TryValidateTargetsForUac(targets))
        {
            return;
        }

        EnqueueInstalledUpdates(targets);
        await Task.CompletedTask;
    }

    private bool TryValidateTargetsForUac(IReadOnlyList<UpdateTarget> targets)
    {
        foreach (var target in targets)
        {
            if (RequiresElevationFor(target.Manager, target.PackageId, "update") &&
                GuardRequiresAdmin(target.Name, true))
            {
                return false;
            }
        }
        return true;
    }

    private void EnqueueInstalledUpdates(IReadOnlyList<UpdateTarget> targets)
    {
        if (targets.Count == 0)
        {
            return;
        }

        AppendLog("INFO",
            $"Queued sequential update for {targets.Count} packages...",
            $"Menambahkan {targets.Count} paket pembaruan ke antrian berurutan...");

        foreach (var item in targets)
        {
            var captured = item;
            var vmItem = _allInstalledItems.FirstOrDefault(x =>
                string.Equals(x.Manager, captured.Manager, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(x.Id, captured.PackageId, StringComparison.OrdinalIgnoreCase));
            EnqueueOperation(
                $"{captured.Manager}:{captured.PackageId}:update",
                captured.Name,
                $"Update ({captured.Manager})",
                async (onProg, ct) =>
                {
                    if (captured.Manager == PackageManagerHubService.ManagerWinget)
                    {
                        CancelPendingInspectorDetails();
                        var app = new EssentialApp
                        {
                            Id = captured.PackageId,
                            Name = captured.Name,
                            WingetId = captured.PackageId,
                            Source = captured.Source,
                        };
                        await WingetService.RunEssentialActionAsync(
                            app,
                            "update",
                            "latest",
                            0,
                            AppendLog,
                            onProg,
                            ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await PackageManagerHubService.RunActionAsync(
                            captured.Manager,
                            captured.PackageId,
                            captured.Source,
                            "update",
                            OutputDirPath,
                            AppendLog,
                            ct,
                            CurrentCargoOptions()).ConfigureAwait(false);
                    }
                    ToolsService.InvalidateStatusCache();
                    ApplyOptimisticPackageMutation(captured.Manager, captured.PackageId, "update");
                    return "catalog";
                },
                iconBitmap: vmItem?.IconBitmap,
                iconManager: captured.Manager,
                iconId: captured.PackageId,
                iconUrl: vmItem?.IconUrl ?? string.Empty);
        }
    }

    [RelayCommand]
    private async Task RunUnifiedSearchAsync()
    {
        var q = (UnifiedSearchQuery ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
        {
            CancelUnifiedSearch();
            _allSearchResults.Clear();
            HasUnifiedSearchStarted = false;
            UnifiedSearchStatusText = string.Empty;
            ApplyFilter();
            return;
        }

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken.None);
        _searchCts.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = _searchCts.Token;
        var token = Interlocked.Increment(ref _searchToken);

        _allSearchResults.Clear();
        FilteredSearchResults.Clear();
        HasUnifiedSearchStarted = true;
        IsSearchingUnified = true;
        UnifiedSearchSourceFilter = "all";
        ScrollSearchResultsToTop?.Invoke();

        var baseDir = OutputDirPath;
        var envs = PackageManagerHubService.DetectManagerEnvs(baseDir);
        var envAvail = envs.ToDictionary(e => e.Id, e => e.Available, StringComparer.OrdinalIgnoreCase);
        var installedSnap = _pkgMgrRows.ToList();

        List<string> CollectAvail(params string[] cands) =>
            cands.Where(c => envAvail.TryGetValue(c, out var ok) && ok).ToList();

        var availJs = CollectAvail(PackageManagerHubService.ManagerNpm, PackageManagerHubService.ManagerPnpm, PackageManagerHubService.ManagerBun);
        var availPy = CollectAvail(PackageManagerHubService.ManagerUv, PackageManagerHubService.ManagerPip);

        var tasks = new List<(string Group, Func<Task<List<SearchResultItemViewModel>>> Run)>();

        if (IsWingetAvailable)
        {
            tasks.Add(("winget", async () =>
            {
                var rows = await WingetService.SearchWingetAsync(q, ct).ConfigureAwait(false);
                var annotated = WingetService.AnnotateSearchRowsInstalled(rows, _wingetById, _regApps, _wingetRows, _ignoredMap);
                return annotated.Select(r => new SearchResultItemViewModel(
                    PackageManagerHubService.ManagerWinget,
                    "winget",
                    r.Id,
                    r.Name,
                    r.Version,
                    r.Source,
                    string.IsNullOrEmpty(r.Match) ? string.Empty : $"Match: {r.Match}",
                    r.Installed,
                    r.InstalledVer,
                    r.Available,
                    r.HasUpdate,
                    r.MatchedBy,
                    [PackageManagerHubService.ManagerWinget],
                    IsBusy,
                    L,
                    RunPackageActionAsync,
                    PinSearchResultToEssentialsAsync,
                    ShowPackageDetailsAsync,
                    !string.IsNullOrWhiteSpace(r.IconUrl)
                        ? r.IconUrl
                        : IconDatabaseService.Default.Lookup(PackageManagerHubService.ManagerWinget, r.Id, r.Name).Icon)).ToList();
            }));
        }

        foreach (var directMgr in new[] { PackageManagerHubService.ManagerScoop, PackageManagerHubService.ManagerChoco })
        {
            if (!envAvail.TryGetValue(directMgr, out var ok) || !ok) continue;
            var mgrId = directMgr;
            tasks.Add((mgrId, async () =>
            {
                var rows = await PackageManagerHubService.SearchPackagesAsync(mgrId, q, baseDir, installedSnap, ct).ConfigureAwait(false);
                return ToSearchItemVms(rows, mgrId, [mgrId]);
            }));
        }

        if (availJs.Count > 0)
        {
            tasks.Add(("js", async () =>
            {
                var rows = await PackageManagerHubService.SearchPackagesAsync(availJs[0], q, baseDir, installedSnap, ct).ConfigureAwait(false);
                rows = PackageManagerHubService.AnnotateInstalledAcrossManagers(rows, availJs, installedSnap);
                return ToSearchItemVms(rows, "js", availJs);
            }));
        }

        if (availPy.Count > 0)
        {
            tasks.Add(("py", async () =>
            {
                var rows = await PackageManagerHubService.SearchPackagesAsync(availPy[0], q, baseDir, installedSnap, ct).ConfigureAwait(false);
                rows = PackageManagerHubService.AnnotateInstalledAcrossManagers(rows, availPy, installedSnap);
                return ToSearchItemVms(rows, "py", availPy);
            }));
        }

        foreach (var devMgr in new[] { PackageManagerHubService.ManagerCargo, PackageManagerHubService.ManagerDotnet, PackageManagerHubService.ManagerPSGallery })
        {
            if (!envAvail.TryGetValue(devMgr, out var ok) || !ok) continue;
            var mgrId = devMgr;
            tasks.Add((mgrId, async () =>
            {
                var rows = await PackageManagerHubService.SearchPackagesAsync(mgrId, q, baseDir, installedSnap, ct).ConfigureAwait(false);
                return ToSearchItemVms(rows, mgrId, [mgrId]);
            }));
        }

        if (tasks.Count == 0)
        {
            IsSearchingUnified = false;
            UnifiedSearchStatusText = L.IsIndonesian
                ? "Tidak ada sumber pencarian aktif (Winget/Scoop/npm/dll)."
                : "No active search sources available (Winget/Scoop/npm/etc.).";
            ApplyFilter();
            return;
        }

        var sourceNames = string.Join(", ", tasks.Select(t => t.Group));
        AppendLog("INFO",
            $"Unified search \"{q}\" across {tasks.Count} active sources ({sourceNames})...",
            $"Pencarian terpadu \"{q}\" di {tasks.Count} sumber aktif ({sourceNames})...");

        var total = tasks.Count;
        var completed = 0;
        UnifiedSearchStatusText = $"0 / {total} ({sourceNames})";

        var running = tasks.Select(async t =>
        {
            try
            {
                var items = await t.Run().ConfigureAwait(false);
                if (token != Volatile.Read(ref _searchToken) || ct.IsCancellationRequested)
                {
                    return;
                }
                var doneCount = Interlocked.Increment(ref completed);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token != Volatile.Read(ref _searchToken)) return;
                    _allSearchResults.AddRange(items);
                    UnifiedSearchStatusText = $"{doneCount} / {total} sources completed ({_allSearchResults.Count} results)";
                    ApplyFilter();
                });
            }
            catch (OperationCanceledException)
            {
                // Ignore cancelled search.
            }
            catch (Exception ex)
            {
                var doneCount = Interlocked.Increment(ref completed);
                AppendLog("WARN", $"[{t.Group}] search failed: {ex.Message}", $"[{t.Group}] pencarian gagal: {ex.Message}");
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token != Volatile.Read(ref _searchToken)) return;
                    UnifiedSearchStatusText = $"{doneCount} / {total} sources completed ({_allSearchResults.Count} results)";
                });
            }
        });

        await Task.WhenAll(running).ConfigureAwait(false);
        if (token == Volatile.Read(ref _searchToken))
        {
            IsSearchingUnified = false;
            ApplyFilter();
        }
    }

    [RelayCommand]
    private void CancelUnifiedSearch()
    {
        Interlocked.Increment(ref _searchToken);
        _searchCts?.Cancel();
        IsSearchingUnified = false;
    }

    [RelayCommand]
    private void ClearUnifiedSearch() => UnifiedSearchQuery = string.Empty;

    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            OpenValidatedUrl(url.Trim());
        }
    }

    [RelayCommand]
    private void ToggleWingetAccelerator()
    {
        try
        {
            var next = !IsWingetAccelerated;
            var status = WingetSettingsService.SetDownloadAccelerator(next);
            IsWingetAccelerated = status.IsAccelerated;
            AppendLog("OK",
                next
                    ? $"Winget download accelerator enabled (downloader={status.Downloader})."
                    : $"Winget download accelerator disabled (downloader={status.Downloader}).",
                next
                    ? $"Percepatan download Winget diaktifkan (downloader={status.Downloader})."
                    : $"Percepatan download Winget dimatikan (downloader={status.Downloader}).");
        }
        catch (Exception ex)
        {
            AppendLog("ERROR",
                $"Failed updating Winget settings.json: {ex.Message}",
                $"Gagal mengubah settings.json Winget: {ex.Message}");
        }
    }

    private void RefreshWingetAcceleratorStatus()
    {
        try
        {
            var status = WingetSettingsService.InspectStatus();
            IsWingetAccelerated = status.IsAccelerated;
        }
        catch (Exception ex)
        {
            IsWingetAccelerated = false;
            AppendLog("WARN",
                $"Failed reading Winget settings.json: {ex.Message}",
                $"Gagal membaca settings.json Winget: {ex.Message}");
        }
    }

    private CargoExecutionOptions CurrentCargoOptions() =>
        CargoExecutionOptions.FromSettings(_settings);

    private void RefreshCargoBinstallStatus()
    {
        try
        {
            IsCargoBinstallInstalled = !string.IsNullOrEmpty(ToolsService.FindCargoBinstallExe(OutputDirPath));
        }
        catch (Exception ex)
        {
            IsCargoBinstallInstalled = false;
            AppendLog("WARN",
                $"Failed probing cargo-binstall status: {ex.Message}",
                $"Gagal memeriksa status cargo-binstall: {ex.Message}");
        }
    }

    private static IReadOnlyList<CargoBuildJobsOption> BuildCargoBuildJobsOptions(int savedJobs)
    {
        var cpuCount = Math.Max(1, Environment.ProcessorCount);
        var values = new SortedSet<int>();
        for (var i = 1; i <= Math.Min(4, cpuCount); i++)
        {
            values.Add(i);
        }
        if (cpuCount > 4)
        {
            values.Add(Math.Max(1, cpuCount / 2));
            values.Add(cpuCount - 1);
            values.Add(cpuCount);
        }
        if (savedJobs > 0)
        {
            values.Add(Math.Clamp(savedJobs, 1, 64));
        }

        var list = new List<CargoBuildJobsOption>(values.Count + 1)
        {
            new(0, $"Auto ({cpuCount} threads)"),
        };
        foreach (var v in values)
        {
            var label = v == 1
                ? "1 thread (Lowest CPU)"
                : (v == cpuCount / 2 && cpuCount >= 4 ? $"{v} threads (Balanced)" : $"{v} threads");
            list.Add(new CargoBuildJobsOption(v, label));
        }
        return list;
    }

    [RelayCommand]
    private Task InstallCargoBinstallAsync()
    {
        var mode = IsCargoBinstallInstalled ? "update" : "install";
        EnqueueOperation(
            $"tool:cargo-binstall:{mode}",
            "cargo-binstall",
            CapitalizeMode(mode),
            async (onProg, ct) =>
            {
                await ToolsService.InstallToolAsync(
                    "cargo-binstall",
                    mode,
                    OutputDirPath,
                    AppendLog,
                    onProg,
                    ct,
                    cargoOptions: CurrentCargoOptions()).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(RefreshCargoBinstallStatus);
                return "runtime";
            },
            iconManager: "cargo",
            iconId: "cargo-binstall");
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task CheckAppUpdateAsync() => CheckAppUpdateInternalAsync(silent: false);

    private async Task CheckAppUpdateInternalAsync(bool silent)
    {
        if (Volatile.Read(ref _downloadingAppUpdateFlag) != 0 ||
            Interlocked.CompareExchange(ref _checkingAppUpdateFlag, 1, 0) != 0)
        {
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsCheckingAppUpdate = true;
            AppUpdateStatusText = L.IsIndonesian
                ? "Memeriksa rilis terbaru..."
                : "Checking latest release...";
        });

        try
        {
            var info = await AppUpdaterService.CheckLatestReleaseAsync(AppVersion).ConfigureAwait(false);
            _latestAppUpdateInfo = info;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                HasAppUpdateAvailable = info.UpdateAvailable && !string.IsNullOrEmpty(info.AssetUrl);
                if (info.UpdateAvailable)
                {
                    AppUpdateStatusText = L.IsIndonesian
                        ? $"Tersedia UniDevUI v{info.LatestVersion} · Dicek {info.CheckedAtText}"
                        : $"Update available: v{info.LatestVersion} · Checked {info.CheckedAtText}";
                }
                else
                {
                    AppUpdateStatusText = L.IsIndonesian
                        ? $"UniDevUI {DisplayVersion} sudah terbaru · Terakhir cek {info.CheckedAtText}"
                        : $"UniDevUI {DisplayVersion} is up to date · Last checked: {info.CheckedAtText}";
                }
            });

            if (!silent)
            {
                AppendLog(
                    info.UpdateAvailable ? "INFO" : "OK",
                    AppUpdateStatusText,
                    AppUpdateStatusText);
            }
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                HasAppUpdateAvailable = false;
                AppUpdateStatusText = L.IsIndonesian
                    ? $"Gagal memeriksa pembaruan: {ex.Message}"
                    : $"Update check failed: {ex.Message}";
            });
            if (!silent)
            {
                AppendLog("WARN", $"App update check failed: {ex.Message}", $"Cek update aplikasi gagal: {ex.Message}");
            }
        }
        finally
        {
            Interlocked.Exchange(ref _checkingAppUpdateFlag, 0);
            await Dispatcher.UIThread.InvokeAsync(() => IsCheckingAppUpdate = false);
        }
    }

    [RelayCommand]
    private async Task DownloadAndRestartUpdateAsync()
    {
        if (_latestAppUpdateInfo is null ||
            !_latestAppUpdateInfo.UpdateAvailable ||
            Interlocked.CompareExchange(ref _downloadingAppUpdateFlag, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            if (string.IsNullOrEmpty(exePath))
            {
                AppendLog("ERROR", "Cannot determine current executable path.", "Tidak dapat menentukan lokasi executable saat ini.");
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                IsDownloadingAppUpdate = true;
                AppUpdateStatusText = L.IsIndonesian
                    ? $"Mengunduh UniDevUI v{_latestAppUpdateInfo.LatestVersion}..."
                    : $"Downloading UniDevUI v{_latestAppUpdateInfo.LatestVersion}...";
            });

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await AppUpdaterService.DownloadAndSchedulePortableRestartAsync(
                _latestAppUpdateInfo,
                exePath,
                ev => ReportProgress(ev, $"UniDevUI v{_latestAppUpdateInfo.LatestVersion}"),
                AppendLog,
                cts.Token).ConfigureAwait(false);

            RequestAppRestartExit?.Invoke();
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                AppUpdateStatusText = L.IsIndonesian
                    ? $"Gagal mengunduh update: {ex.Message}"
                    : $"Update download failed: {ex.Message}";
            });
            AppendLog("ERROR", $"Portable update failed: {ex.Message}", $"Pembaruan portable gagal: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _downloadingAppUpdateFlag, 0);
            await Dispatcher.UIThread.InvokeAsync(() => IsDownloadingAppUpdate = false);
        }
    }

    [RelayCommand]
    private void CloseDetails() => IsDetailsOpen = false;

    [RelayCommand]
    private void OpenDetailsHomepage()
    {
        var url = SelectedPackageDetails?.Homepage;
        if (!string.IsNullOrWhiteSpace(url))
        {
            OpenValidatedUrl(url);
        }
    }

    [RelayCommand]
    private Task CheckLtsUpdatesAsync() => RunUpdateCheckCoreAsync(checkRuntimes: true, checkTools: true);

    [RelayCommand]
    private Task CheckRuntimeUpdatesAsync() => RunUpdateCheckCoreAsync(checkRuntimes: true, checkTools: false);

    [RelayCommand]
    private Task CheckToolUpdatesAsync() => RunUpdateCheckCoreAsync(checkRuntimes: false, checkTools: true);

    private async Task RunUpdateCheckCoreAsync(bool checkRuntimes, bool checkTools)
    {
        if (!TryBeginTask(out var ct)) return;

        try
        {
            var progressMsg = (checkRuntimes, checkTools) switch
            {
                (true, false) => L.IsIndonesian ? "Memeriksa versi LTS & stabil runtime..." : "Checking runtime LTS & stable versions...",
                (false, true) => L.IsIndonesian ? "Memeriksa versi terbaru CLI & package manager..." : "Checking latest CLI & package manager versions...",
                _ => L.IsIndonesian ? "Memeriksa versi LTS runtime & tool..." : "Checking runtime LTS & tool versions...",
            };
            SetProgress("install", -1, progressMsg);

            if (checkRuntimes && checkTools)
            {
                AppendLog("INFO",
                    "Checking latest LTS & stable versions for runtimes and CLI/SDK tools...",
                    "Memeriksa versi LTS & stabil terbaru untuk runtime dan CLI/SDK tools...");
            }
            else if (checkRuntimes)
            {
                AppendLog("INFO",
                    "Checking latest LTS & stable versions for portable runtimes...",
                    "Memeriksa versi LTS & stabil terbaru untuk portable runtimes...");
            }
            else
            {
                AppendLog("INFO",
                    "Checking latest versions for CLI/SDK tools & package managers...",
                    "Memeriksa versi terbaru untuk CLI/SDK tools & package managers...");
            }

            var confPath = checkRuntimes ? PackagesConfigService.EnsureConfig(_appDir) : string.Empty;
            var pkgs = checkRuntimes ? PackagesConfigService.ParseFile(confPath).Packages : [];

            var ltsTask = checkRuntimes
                ? LtsUpdaterService.FetchAllUpdatesAsync(pkgs, 4, AppendLog, ct)
                : Task.FromResult(new Dictionary<string, List<VersionEntry>>(StringComparer.OrdinalIgnoreCase));
            var toolsTask = checkTools
                ? ToolsService.RefreshLatestToolVersionsAsync(AppendLog, ct)
                : Task.FromResult(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

            await Task.WhenAll(ltsTask, toolsTask).ConfigureAwait(false);

            var updates = await ltsTask.ConfigureAwait(false);
            var toolResults = await toolsTask.ConfigureAwait(false);

            foreach (var kv in toolResults)
            {
                AppendLog("OK",
                    $"[tool:{kv.Key}] latest version: {kv.Value}",
                    $"[tool:{kv.Key}] versi terbaru: {kv.Value}");
            }

            if (updates.Count > 0)
            {
                PackagesConfigService.UpdateVersionsInFile(confPath, updates);
                _settings.LastCheckUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                SettingsService.Save(_settings);

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    LastLtsCheck = DateTime.Now.ToString("HH:mm:ss");
                    LoadConfigurations(initialLoad: false, silent: true);
                });

                if (checkTools)
                {
                    AppendLog("OK",
                        $"Update check finished: packages.conf updated ({updates.Count} runtimes), {toolResults.Count} CLI/SDK tools checked.",
                        $"Pengecekan update selesai: packages.conf diperbarui ({updates.Count} runtime), {toolResults.Count} CLI/SDK tool diperiksa.");
                }
                else
                {
                    AppendLog("OK",
                        $"Runtime update check finished: packages.conf updated ({updates.Count} runtimes).",
                        $"Pengecekan update runtime selesai: packages.conf diperbarui ({updates.Count} runtime).");
                }
            }
            else if (toolResults.Count > 0)
            {
                _settings.LastCheckUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                SettingsService.Save(_settings);
                await Dispatcher.UIThread.InvokeAsync(() => LastLtsCheck = DateTime.Now.ToString("HH:mm:ss"));

                AppendLog("OK",
                    $"Update check finished: {toolResults.Count} CLI/SDK tools checked.",
                    $"Pengecekan update selesai: {toolResults.Count} CLI/SDK tool diperiksa.");
            }
            else
            {
                AppendLog("WARN",
                    "Update check finished: no updates could be fetched from upstream sources.",
                    "Pengecekan update selesai: tidak ada pembaruan yang berhasil diambil dari sumber resmi.");
            }

            await RefreshRuntimeDashboardAsync(probeSizes: checkRuntimes).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            AppendLog("WARN", "Update check cancelled.", "Pemeriksaan update dibatalkan.");
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", $"Update check failed: {ex.Message}", $"Pemeriksaan update gagal: {ex.Message}");
        }
        finally
        {
            EndTask();
        }
    }

    [RelayCommand]
    private async Task SyncDefaultPackagesAsync()
    {
        var pkgConf = PackagesConfigService.EnsureConfig(_appDir);
        var essConf = EssentialsConfigService.EnsureConfig(_appDir);

        var addedPkg = PackagesConfigService.SyncMissingDefaults(pkgConf);
        var addedEss = EssentialsConfigService.SyncMissingDefaults(essConf);

        if (addedPkg.Count == 0 && addedEss.Count == 0)
        {
            AppendLog("INFO",
                "All built-in apps are already present in packages.conf and essentials.conf.",
                "Semua aplikasi bawaan sudah tersedia di packages.conf dan essentials.conf.");
        }
        else
        {
            if (addedPkg.Count > 0)
            {
                AppendLog("OK",
                    $"Added built-in apps to packages.conf: {string.Join(", ", addedPkg)}",
                    $"Menambahkan aplikasi bawaan ke packages.conf: {string.Join(", ", addedPkg)}");
            }
            if (addedEss.Count > 0)
            {
                AppendLog("OK",
                    $"Added built-in apps to essentials.conf: {string.Join(", ", addedEss)}",
                    $"Menambahkan aplikasi bawaan ke essentials.conf: {string.Join(", ", addedEss)}");
            }
        }

        LoadConfigurations(initialLoad: false, silent: true);
        await Task.WhenAll(
            RefreshRuntimeDashboardAsync(probeSizes: true),
            RefreshWindowsAppsCatalogAsync(syncIcons: false));
    }

    [RelayCommand]
    private async Task PickOutputFolderAsync()
    {
        if (IsBusy || PickFolderAsync is null) return;
        var title = L.IsIndonesian
            ? "Pilih Folder Output Ekstraksi UniDevUI"
            : "Select UniDevUI Extraction Output Directory";
        var selected = await PickFolderAsync(title, OutputDirPath);
        if (string.IsNullOrWhiteSpace(selected)) return;

        var norm = PathManagerService.NormalizePath(selected);
        Directory.CreateDirectory(norm);
        _settings.BaseDir = norm;
        SettingsService.Save(_settings);
        OutputDirPath = norm;

        AppendLog("OK",
            $"Output extraction path changed to: {norm}",
            $"Folder output ekstraksi diubah ke: {norm}");
        ToolsService.InvalidateStatusCache();
        await RefreshRuntimeDashboardAsync(probeSizes: false);
    }

    [RelayCommand]
    private void CancelActiveTask()
    {
        var cts = Volatile.Read(ref _activeTaskCts);
        if (cts is null)
        {
            return;
        }
        try
        {
            if (!cts.IsCancellationRequested)
            {
                AppendLog("WARN", "Cancelling active background task...", "Membatalkan tugas yang sedang berjalan...");
                cts.Cancel();
            }
        }
        catch (ObjectDisposedException)
        {
            // Task finished concurrently.
        }
    }

    [RelayCommand]
    private async Task RefreshToolsAsync()
    {
        ToolsService.InvalidateStatusCache();
        await RefreshRuntimeDashboardAsync(probeSizes: false);
        AppendLog("OK",
            "CLI/SDK tools & package managers status refreshed.",
            "Status CLI/SDK tool & package manager diperbarui.");
    }

    [RelayCommand]
    private async Task AddUserPathFolderAsync()
    {
        if (IsBusy || PickFolderAsync is null) return;
        var title = L.IsIndonesian
            ? "Pilih Folder untuk Ditambahkan ke User PATH"
            : "Select Folder to Add to User PATH";
        var selected = await PickFolderAsync(title, OutputDirPath);
        if (string.IsNullOrWhiteSpace(selected)) return;
        await AddCustomDirToPathAsync(selected);
    }

    [RelayCommand]
    private async Task CleanUserPathAsync()
    {
        if (IsBusy) return;
        try
        {
            var (removed, _) = await Task.Run(PathManagerService.CleanUserPathEntries);
            if (removed.Count == 0)
            {
                AppendLog("INFO",
                    "No duplicate or malformed entries found in User PATH (missing folders are preserved for safety).",
                    "Tidak ada entri duplikat atau tidak valid di User PATH (folder hilang dipertahankan demi keamanan).");
            }
            else
            {
                AppendLog("OK",
                    $"Cleaned {removed.Count} duplicate/malformed User PATH entries.",
                    $"Membersihkan {removed.Count} entri User PATH duplikat/tidak valid.");
            }
            await RefreshRuntimeDashboardAsync(probeSizes: false);
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", ex.Message, ex.Message);
        }
    }

    [RelayCommand]
    private async Task RefreshUserPathAsync()
    {
        await RefreshRuntimeDashboardAsync(probeSizes: false);
        OnPropertyChanged(nameof(CanRestorePreviousPath));
        AppendLog("OK",
            $"User PATH reloaded ({CountUserPaths} entries).",
            $"User PATH dimuat ulang ({CountUserPaths} entri).");
    }

    [RelayCommand]
    private async Task RestorePreviousUserPathAsync()
    {
        if (IsBusy) return;
        try
        {
            var count = await Task.Run(() => PathManagerService.RestorePreviousUserPath());
            AppendLog("OK",
                $"Restored previous User PATH ({count} entries).",
                $"User PATH sebelumnya berhasil dipulihkan ({count} entri).");
            ToolsService.InvalidateStatusCache();
            await RefreshRuntimeDashboardAsync(probeSizes: false);
            OnPropertyChanged(nameof(CanRestorePreviousPath));
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", $"Failed restoring User PATH: {ex.Message}", $"Gagal memulihkan User PATH: {ex.Message}");
        }
    }

    [RelayCommand]
    private void OpenActiveConfigFile()
    {
        var path = IsRuntimesTab
            ? PackagesConfigService.EnsureConfig(_appDir)
            : EssentialsConfigService.EnsureConfig(_appDir);
        OpenExistingPath(path);
    }

    [RelayCommand]
    private void OpenOutputFolder()
    {
        Directory.CreateDirectory(OutputDirPath);
        OpenExistingPath(OutputDirPath);
    }

    [RelayCommand]
    private void ToggleAbout() => IsAboutOpen = !IsAboutOpen;

    [RelayCommand]
    private void CloseAbout() => IsAboutOpen = false;

    [RelayCommand]
    private void ToggleTerminal() => IsTerminalCollapsed = !IsTerminalCollapsed;

    [RelayCommand]
    private void ClearLogs()
    {
        TerminalLogs.Clear();
        FilteredLogs.Clear();
        OnPropertyChanged(nameof(TerminalLogCount));
        OnPropertyChanged(nameof(TerminalStatusText));
    }

    // --- Tab 2 Item Action Handlers ---

    private Task RunEssentialActionAsync(string appId, string mode, string version)
    {
        var target = _allEssentials.FirstOrDefault(a => string.Equals(a.Id, appId, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            AppendLog("ERROR", $"App {appId} not found in essentials.conf.", $"Aplikasi {appId} tidak ditemukan di essentials.conf.");
            return Task.CompletedTask;
        }

        if (GuardRequiresAdmin(target.Name, target.RequiresUac))
        {
            return Task.CompletedTask;
        }

        var vmEss = _allEssentialItems.FirstOrDefault(e => string.Equals(e.Id, target.Id, StringComparison.OrdinalIgnoreCase));
        var opLabel = CapitalizeMode(mode);
        EnqueueOperation(
            $"winget:{target.WingetId}:{mode}",
            target.Name,
            opLabel,
            async (onProg, ct) =>
            {
                CancelPendingInspectorDetails();
                AppendLog("INFO",
                    $"Executing Winget {mode} for {target.Name} ({target.WingetId})...",
                    $"Menjalankan Winget {mode} untuk {target.Name} ({target.WingetId})...");
                await WingetService.RunEssentialActionAsync(
                    target,
                    mode,
                    version,
                    0,
                    AppendLog,
                    onProg,
                    ct).ConfigureAwait(false);
                AppendLog("OK",
                    $"{target.Name} ({mode}) completed.",
                    $"{target.Name} ({mode}) selesai diproses.");
                ApplyOptimisticPackageMutation(PackageManagerHubService.ManagerWinget, target.WingetId, mode);
                return "catalog";
            },
            iconBitmap: vmEss?.IconBitmap,
            iconManager: PackageManagerHubService.ManagerWinget,
            iconId: target.WingetId);
        return Task.CompletedTask;
    }

    private Task RunPackageActionAsync(string manager, string pkgId, string name, string source, string mode)
    {
        var mgr = PackageManagerHubService.NormalizeManager(manager);
        var trimmedId = (pkgId ?? string.Empty).Trim();
        var display = string.IsNullOrWhiteSpace(name) ? trimmedId : name.Trim();
        if (string.IsNullOrEmpty(trimmedId)) return Task.CompletedTask;

        if (GuardRequiresAdmin(display, RequiresElevationFor(mgr, trimmedId, mode)))
        {
            return Task.CompletedTask;
        }

        var vmPkgIcon = _allInstalledItems.FirstOrDefault(x =>
                            string.Equals(x.Manager, mgr, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(x.Id, trimmedId, StringComparison.OrdinalIgnoreCase))?.IconBitmap
                        ?? _allSearchResults.FirstOrDefault(x =>
                            string.Equals(x.Manager, mgr, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(x.Id, trimmedId, StringComparison.OrdinalIgnoreCase))?.IconBitmap
                        ?? _allEssentialItems.FirstOrDefault(x =>
                            string.Equals(x.WingetId, trimmedId, StringComparison.OrdinalIgnoreCase))?.IconBitmap;

        var opLabel = $"{CapitalizeMode(mode)} ({mgr})";

        if (mgr == PackageManagerHubService.ManagerWinget)
        {
            var app = new EssentialApp
            {
                Id = trimmedId,
                Name = display,
                WingetId = trimmedId,
                Source = string.IsNullOrWhiteSpace(source) ? "winget" : source,
            };
            EnqueueOperation(
                $"winget:{trimmedId}:{mode}",
                display,
                opLabel,
                async (onProg, wCt) =>
                {
                    CancelPendingInspectorDetails();
                    AppendLog("INFO",
                        $"Executing Winget {mode} for {display} ({trimmedId})...",
                        $"Menjalankan Winget {mode} untuk {display} ({trimmedId})...");
                    await WingetService.RunEssentialActionAsync(
                        app,
                        mode,
                        "latest",
                        0,
                        AppendLog,
                        onProg,
                        wCt).ConfigureAwait(false);
                    AppendLog("OK", $"{display} ({mode}) completed.", $"{display} ({mode}) selesai diproses.");
                    ApplyOptimisticPackageMutation(PackageManagerHubService.ManagerWinget, trimmedId, mode);
                    return "catalog";
                },
                iconBitmap: vmPkgIcon,
                iconManager: mgr,
                iconId: trimmedId);
            return Task.CompletedTask;
        }

        if (!PackageManagerHubService.IsSupportedExtraManager(mgr))
        {
            AppendLog("ERROR", $"Unsupported package manager: {manager}", $"Package manager tidak didukung: {manager}");
            return Task.CompletedTask;
        }

        EnqueueOperation(
            $"{mgr}:{trimmedId}:{mode}",
            display,
            opLabel,
            async (_, ct) =>
            {
                AppendLog("INFO", $"[{mgr}] {mode} {display}...", $"[{mgr}] menjalankan {mode} {display}...");
                await PackageManagerHubService.RunActionAsync(
                    mgr,
                    trimmedId,
                    source,
                    mode,
                    OutputDirPath,
                    AppendLog,
                    ct,
                    CurrentCargoOptions()).ConfigureAwait(false);
                ToolsService.InvalidateStatusCache();
                AppendLog("OK", $"[{mgr}] {mode} {display} completed.", $"[{mgr}] {mode} {display} selesai.");
                ApplyOptimisticPackageMutation(mgr, trimmedId, mode);
                return "catalog";
            },
            iconBitmap: vmPkgIcon,
            iconManager: mgr,
            iconId: trimmedId);
        return Task.CompletedTask;
    }

    private async Task SkipInstalledVersionAsync(string manager, string id, string name, string source, string skipVer)
    {
        var mgr = PackageManagerHubService.NormalizeManager(manager);
        var cleanVer = (skipVer ?? string.Empty).Trim().TrimStart('v', 'V');
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrEmpty(cleanVer)) return;

        var ignConf = IgnoredConfigService.EnsureConfig(_appDir);
        var storeId = PackageManagerHubService.IgnoreKey(mgr, id);
        var display = string.IsNullOrWhiteSpace(name) ? id : name;
        var storeSrc = string.IsNullOrWhiteSpace(source) || (mgr != PackageManagerHubService.ManagerWinget && !string.Equals(source, mgr, StringComparison.OrdinalIgnoreCase))
            ? mgr
            : source;

        IgnoredConfigService.AddIgnoredApp(ignConf, new IgnoredApp
        {
            Id = storeId,
            Name = display,
            Source = storeSrc,
            WingetPinned = false,
            SkippedVersion = cleanVer,
            Reason = $"Skipped v{cleanVer} via UniDevUI",
        });

        AppendLog("OK",
            $"Skipped v{cleanVer} for {display} ({storeId}); newer versions will notify normally.",
            $"Melewati v{cleanVer} untuk {display} ({storeId}); versi lebih baru tetap akan diberitahukan.");
        LoadConfigurations(initialLoad: false, silent: true);
        await RebuildCatalogViewsAsync();
    }

    private async Task PauseInstalledApp7dAsync(string manager, string id, string name, string source)
    {
        var mgr = PackageManagerHubService.NormalizeManager(manager);
        if (string.IsNullOrWhiteSpace(id)) return;

        var ignConf = IgnoredConfigService.EnsureConfig(_appDir);
        var storeId = PackageManagerHubService.IgnoreKey(mgr, id);
        var display = string.IsNullOrWhiteSpace(name) ? id : name;
        var untilDate = DateTime.Now.AddDays(7).ToString("yyyy-MM-dd");
        var storeSrc = string.IsNullOrWhiteSpace(source) || (mgr != PackageManagerHubService.ManagerWinget && !string.Equals(source, mgr, StringComparison.OrdinalIgnoreCase))
            ? mgr
            : source;

        IgnoredConfigService.AddIgnoredApp(ignConf, new IgnoredApp
        {
            Id = storeId,
            Name = display,
            Source = storeSrc,
            WingetPinned = false,
            PauseUntil = untilDate,
            Reason = $"Paused updates until {untilDate} via UniDevUI",
        });

        AppendLog("OK",
            $"Paused update alerts for {display} ({storeId}) until {untilDate} (7 days).",
            $"Menunda notifikasi update untuk {display} ({storeId}) hingga {untilDate} (7 hari).");
        LoadConfigurations(initialLoad: false, silent: true);
        await RebuildCatalogViewsAsync();
    }

    private async Task IgnoreInstalledAppAsync(string manager, string id, string name, string source)
    {
        var mgr = PackageManagerHubService.NormalizeManager(manager);
        var trimmedId = (id ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedId)) return;

        var ignConf = IgnoredConfigService.EnsureConfig(_appDir);
        var display = string.IsNullOrWhiteSpace(name) ? trimmedId : name;
        var pinned = false;

        if (mgr == PackageManagerHubService.ManagerWinget && WingetService.IsManageableWingetId(trimmedId))
        {
            try
            {
                await WingetService.WingetPinAddAsync(trimmedId, source, AppendLog).ConfigureAwait(false);
                pinned = true;
            }
            catch (Exception ex)
            {
                AppendLog("WARN",
                    $"Saved {display} to ignored_updates.conf, but Windows Winget pin returned: {ex.Message}",
                    $"{display} disimpan ke ignored_updates.conf, tetapi winget pin mengembalikan: {ex.Message}");
            }
        }

        var storeId = PackageManagerHubService.IgnoreKey(mgr, trimmedId);
        var storeSrc = string.IsNullOrWhiteSpace(source) || (mgr != PackageManagerHubService.ManagerWinget && !string.Equals(source, mgr, StringComparison.OrdinalIgnoreCase))
            ? mgr
            : source;

        IgnoredConfigService.AddIgnoredApp(ignConf, new IgnoredApp
        {
            Id = storeId,
            Name = display,
            Source = storeSrc,
            WingetPinned = pinned,
            Reason = "Ignored via UniDevUI",
        });

        AppendLog("OK",
            pinned
                ? $"Ignored {display} ({trimmedId}) in UniDevUI & pinned blocking in Windows Winget."
                : $"Ignored {display} ({storeId}) in ignored_updates.conf.",
            pinned
                ? $"Mengabaikan {display} ({trimmedId}) di UniDevUI & mengunci pin Winget di Windows."
                : $"Mengabaikan {display} ({storeId}) di ignored_updates.conf.");

        await Dispatcher.UIThread.InvokeAsync(() => LoadConfigurations(initialLoad: false, silent: true));
        await RebuildCatalogViewsAsync().ConfigureAwait(false);
    }

    private async Task RestoreInstalledAppAsync(string manager, string id)
    {
        var mgr = PackageManagerHubService.NormalizeManager(manager);
        var trimmedId = (id ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedId)) return;

        var ignConf = IgnoredConfigService.EnsureConfig(_appDir);
        var storeId = PackageManagerHubService.IgnoreKey(mgr, trimmedId);
        var (removed, found) = IgnoredConfigService.RemoveIgnoredApp(ignConf, storeId);
        if (!found && storeId != trimmedId)
        {
            (removed, found) = IgnoredConfigService.RemoveIgnoredApp(ignConf, trimmedId);
        }

        var display = !string.IsNullOrWhiteSpace(removed?.Name) ? removed.Name : trimmedId;
        if (mgr == PackageManagerHubService.ManagerWinget && WingetService.IsManageableWingetId(trimmedId))
        {
            try
            {
                await WingetService.WingetPinRemoveAsync(trimmedId, removed?.Source, AppendLog).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                AppendLog("WARN",
                    $"Removed {display} from ignored_updates.conf, but Windows Winget unpin returned: {ex.Message}",
                    $"{display} dihapus dari ignored_updates.conf, tetapi winget pin remove mengembalikan: {ex.Message}");
            }
        }

        if (found)
        {
            AppendLog("OK",
                $"Restored {display} ({trimmedId}) to active Installed & Updates lists.",
                $"Mengembalikan {display} ({trimmedId}) ke daftar Installed & Updates aktif.");
        }

        await Dispatcher.UIThread.InvokeAsync(() => LoadConfigurations(initialLoad: false, silent: true));
        await RebuildCatalogViewsAsync().ConfigureAwait(false);
    }

    private async Task PinSearchResultToEssentialsAsync(string name, string wingetId, string source)
    {
        var essConf = EssentialsConfigService.EnsureConfig(_appDir);
        var desc = $"Added via Winget Search ({wingetId})";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var det = await WingetService.ShowPackageDetailsAsync(wingetId, source, probeInstallerSize: false, cts.Token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(det.Description))
            {
                var firstLine = det.Description.Replace("\r\n", "\n").Split('\n')[0].Trim();
                if (firstLine.Length > 140) firstLine = firstLine[..139] + "…";
                desc = !string.IsNullOrWhiteSpace(det.Publisher) ? $"{det.Publisher} — {firstLine}" : firstLine;
            }
            else if (!string.IsNullOrWhiteSpace(det.Publisher))
            {
                desc = $"Published by {det.Publisher} ({wingetId})";
            }
        }
        catch
        {
            // Keep default description if metadata fetch times out.
        }

        var added = EssentialsConfigService.AppendCustomApp(essConf, new EssentialApp
        {
            Name = name,
            Category = "utilities",
            WingetId = wingetId,
            Source = string.IsNullOrWhiteSpace(source) ? "winget" : source,
            Description = desc,
        });

        AppendLog(added ? "OK" : "INFO",
            added
                ? $"Pinned {name} ({wingetId}) to essentials.conf."
                : $"{name} ({wingetId}) is already present in essentials.conf.",
            added
                ? $"Menambahkan {name} ({wingetId}) ke essentials.conf."
                : $"{name} ({wingetId}) sudah ada di essentials.conf.");

        await Dispatcher.UIThread.InvokeAsync(() => LoadConfigurations(initialLoad: false, silent: true));
        await RebuildCatalogViewsAsync().ConfigureAwait(false);
    }

    private PackageDetails? TryBuildLocalUnmanagedWingetDetails(string manager, string id, string name, string source)
    {
        if (!string.Equals(PackageManagerHubService.NormalizeManager(manager), PackageManagerHubService.ManagerWinget, StringComparison.OrdinalIgnoreCase) ||
            WingetService.IsManageableWingetId(id))
        {
            return null;
        }

        var rawId = (id ?? string.Empty).Trim();
        var isMsix = rawId.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase);
        var isArp = rawId.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) ||
                    rawId.StartsWith(@"LOCAL\", StringComparison.OrdinalIgnoreCase);

        var installedItem = _allInstalledItems.FirstOrDefault(i =>
            string.Equals(i.Manager, PackageManagerHubService.ManagerWinget, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(i.Id, rawId, StringComparison.OrdinalIgnoreCase));

        var version = installedItem?.InstalledVer ?? string.Empty;
        var publisher = string.Empty;
        if (isArp)
        {
            var lastSlash = rawId.LastIndexOf('\\');
            var subKey = lastSlash >= 0 && lastSlash + 1 < rawId.Length ? rawId[(lastSlash + 1)..].Trim() : string.Empty;
            var reg = _regApps.FirstOrDefault(r =>
                (!string.IsNullOrEmpty(subKey) && string.Equals(r.SubKeyName, subKey, StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(r.DisplayName, name, StringComparison.OrdinalIgnoreCase));
            if (reg is not null)
            {
                publisher = reg.Publisher;
                if (string.IsNullOrEmpty(version)) version = reg.DisplayVersion;
            }
        }
        else if (isMsix)
        {
            var rest = rawId[5..];
            var dot = rest.IndexOf('.');
            if (dot > 0)
            {
                publisher = rest[..dot];
            }
        }

        var resolvedSource = !string.IsNullOrWhiteSpace(source)
            ? source
            : (isMsix ? "MSIX" : (isArp ? "Windows Registry (ARP)" : "Local Windows App"));

        var description = isMsix
            ? (L.IsIndonesian
                ? "Aplikasi MSIX / paket sistem Windows lokal. Metadata katalog Winget daring tidak tersedia untuk entri ini."
                : "Local Windows MSIX / system package. Online Winget catalog metadata is not available for this entry.")
            : (L.IsIndonesian
                ? "Aplikasi desktop terdeteksi dari Windows Registry (ARP). Metadata katalog Winget daring tidak tersedia untuk entri ini."
                : "Desktop application detected from Windows Registry (ARP). Online Winget catalog metadata is not available for this entry.");

        return new PackageDetails
        {
            Manager = PackageManagerHubService.ManagerWinget,
            Id = rawId,
            Name = string.IsNullOrWhiteSpace(name) ? rawId : name,
            Version = version,
            Source = resolvedSource,
            Publisher = publisher,
            InstallerType = isMsix ? "msix" : (isArp ? "arp" : string.Empty),
            Description = description,
            IconUrl = IconDatabaseService.Default.Lookup(manager, rawId, name).Icon,
            Loaded = true,
        };
    }

    private void CancelPendingInspectorDetails()
    {
        Interlocked.Increment(ref _inspectorDetailsSeq);
        var oldCts = Interlocked.Exchange(ref _inspectorDetailsCts, null);
        try { oldCts?.Cancel(); } catch { }
        try { oldCts?.Dispose(); } catch { }
    }

    private async Task LoadInspectorDetailsAsync(string manager, string id, string name, string source)
    {
        var seq = Interlocked.Increment(ref _inspectorDetailsSeq);
        var prevCts = Interlocked.Exchange(ref _inspectorDetailsCts, null);
        try { prevCts?.Cancel(); } catch { }
        try { prevCts?.Dispose(); } catch { }

        var localDetails = TryBuildLocalUnmanagedWingetDetails(manager, id, name, source);
        if (localDetails is not null)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (seq != Volatile.Read(ref _inspectorDetailsSeq)) return;
                IsDetailsLoading = false;
                SelectedPackageDetails = localDetails;
            });
            return;
        }

        var detailsCts = new CancellationTokenSource();
        var replaced = Interlocked.Exchange(ref _inspectorDetailsCts, detailsCts);
        if (replaced is not null)
        {
            try { replaced.Cancel(); } catch { }
            try { replaced.Dispose(); } catch { }
        }
        var detCt = detailsCts.Token;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (seq != Volatile.Read(ref _inspectorDetailsSeq)) return;
            IsDetailsLoading = true;
            SelectedPackageDetails = new PackageDetails
            {
                Manager = manager,
                Id = id,
                Name = string.IsNullOrWhiteSpace(name) ? id : name,
                Source = source,
            };
        });

        try
        {
            var det = await PackageManagerHubService.GetPackageDetailsAsync(manager, id, source, OutputDirPath, detCt).ConfigureAwait(false);
            if (seq != Volatile.Read(ref _inspectorDetailsSeq) || detCt.IsCancellationRequested) return;
            if (string.IsNullOrWhiteSpace(det.Name)) det.Name = name;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (seq == Volatile.Read(ref _inspectorDetailsSeq))
                {
                    SelectedPackageDetails = det;
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Dibatalkan karena pengguna berpindah item atau memulai instalasi/update Winget.
        }
        catch (Exception ex)
        {
            if (seq != Volatile.Read(ref _inspectorDetailsSeq)) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (seq == Volatile.Read(ref _inspectorDetailsSeq))
                {
                    SelectedPackageDetails = new PackageDetails
                    {
                        Manager = manager,
                        Id = id,
                        Name = string.IsNullOrWhiteSpace(name) ? id : name,
                        Source = source,
                        Description = ex.Message,
                    };
                }
            });
        }
        finally
        {
            if (ReferenceEquals(Interlocked.CompareExchange(ref _inspectorDetailsCts, null, detailsCts), detailsCts))
            {
                try { detailsCts.Dispose(); } catch { }
            }
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (seq == Volatile.Read(ref _inspectorDetailsSeq))
                {
                    IsDetailsLoading = false;
                }
            });
        }
    }

    private void TriggerInspectorDetailsForActiveSelection()
    {
        if (IsSectionApps && SelectedEssentialItem is not null)
        {
            _ = LoadInspectorDetailsAsync(PackageManagerHubService.ManagerWinget, SelectedEssentialItem.WingetId, SelectedEssentialItem.Name, SelectedEssentialItem.Source);
        }
        else if (IsSectionInstalledOrUpdates && SelectedInstalledItem is not null)
        {
            _ = LoadInspectorDetailsAsync(SelectedInstalledItem.Manager, SelectedInstalledItem.Id, SelectedInstalledItem.Name, SelectedInstalledItem.Source);
        }
        else if (IsSectionSearch && SelectedSearchItem is not null)
        {
            _ = LoadInspectorDetailsAsync(SelectedSearchItem.Manager, SelectedSearchItem.Id, SelectedSearchItem.Name, SelectedSearchItem.Source);
        }
    }

    private void NotifyInspectorVisibility()
    {
        OnPropertyChanged(nameof(HasSelectedRuntimePackage));
        OnPropertyChanged(nameof(HasSelectedToolItem));
        OnPropertyChanged(nameof(HasSelectedEssentialItem));
        OnPropertyChanged(nameof(HasSelectedInstalledItem));
        OnPropertyChanged(nameof(HasSelectedSearchItem));
        OnPropertyChanged(nameof(ShowInspectorAppMetadata));
        OnPropertyChanged(nameof(InspectorHasEmptySelection));
    }

    private async Task ShowPackageDetailsAsync(string manager, string id, string name, string source)
    {
        IsDetailsOpen = true;
        var localDetails = TryBuildLocalUnmanagedWingetDetails(manager, id, name, source);
        if (localDetails is not null)
        {
            IsDetailsLoading = false;
            SelectedPackageDetails = localDetails;
            return;
        }

        IsDetailsLoading = true;
        SelectedPackageDetails = new PackageDetails
        {
            Manager = manager,
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? id : name,
            Source = source,
        };

        try
        {
            var det = await PackageManagerHubService.GetPackageDetailsAsync(manager, id, source, OutputDirPath).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(det.Name)) det.Name = name;
            await Dispatcher.UIThread.InvokeAsync(() => SelectedPackageDetails = det);
        }
        catch (Exception ex)
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                SelectedPackageDetails = new PackageDetails
                {
                    Manager = manager,
                    Id = id,
                    Name = string.IsNullOrWhiteSpace(name) ? id : name,
                    Source = source,
                    Description = $"Failed loading metadata: {ex.Message}",
                };
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsDetailsLoading = false);
        }
    }

    // --- Tab 1 Item Action Handlers ---

    private Task DownloadAndInstallAsync(string appId, string version)
    {
        var pkg = _allPackages.FirstOrDefault(p => string.Equals(p.Id, appId, StringComparison.OrdinalIgnoreCase));
        var ver = pkg?.Versions.FirstOrDefault(v => string.Equals(v.Version, version, StringComparison.OrdinalIgnoreCase));
        if (pkg is null || ver is null)
        {
            AppendLog("ERROR",
                $"Package {appId} version {version} not found in packages.conf.",
                $"Paket {appId} versi {version} tidak ditemukan di packages.conf.");
            return Task.CompletedTask;
        }

        var pkgItem = _allPackageItems.FirstOrDefault(p => string.Equals(p.Id, pkg.Id, StringComparison.OrdinalIgnoreCase));
        EnqueueOperation(
            $"rt:{pkg.Id}:{ver.Version}",
            $"{pkg.Name} v{ver.Version}",
            "Install",
            async (onProg, ct) =>
            {
                _selectedVersionByApp[appId] = version;
                var baseDir = OutputDirPath;
                var cacheDir = Path.Combine(baseDir, "_cache");

                AppendLog("INFO",
                    $"Downloading {pkg.Name} v{ver.Version} -> {ver.Url}",
                    $"Memulai download {pkg.Name} v{ver.Version} -> {ver.Url}");

                var archivePath = await ArchiveService.DownloadFileAsync(
                    ver.Url,
                    cacheDir,
                    onProg,
                    AppendLog,
                    ct).ConfigureAwait(false);

                var targetExtractDir = Path.Combine(baseDir, pkg.Id, ver.Version);
                AppendLog("INFO",
                    $"Download complete ({Path.GetFileName(archivePath)}). Extracting to {targetExtractDir}...",
                    $"Download selesai ({Path.GetFileName(archivePath)}). Mengekstrak ke {targetExtractDir}...");

                var installDir = await ArchiveService.InstallPackageAsync(
                    archivePath,
                    baseDir,
                    pkg.Id,
                    ver.Version,
                    onProg,
                    AppendLog,
                    ct).ConfigureAwait(false);

                TryDeleteFile(archivePath);
                var binDir = ArchiveService.ResolveBinDir(installDir, pkg.BinSubdir, pkg.Binary);
                AppendLog("OK",
                    $"{pkg.Name} v{ver.Version} installed at {installDir} (binary dir: {binDir})",
                    $"{pkg.Name} v{ver.Version} terpasang di {installDir} (binary dir: {binDir})");
                AppendLog("INFO",
                    "Windows PATH was not modified automatically. Click \"Add to PATH\" to activate this version.",
                    "PATH Windows tidak diubah otomatis. Klik tombol \"Tambah ke PATH\" jika ingin mengaktifkan versi ini.");
                return "runtime";
            },
            iconBitmap: pkgItem?.IconBitmap,
            iconManager: "runtime",
            iconId: pkg.Id);
        return Task.CompletedTask;
    }

    private async Task AddToPathAsync(string appId, string version)
    {
        var pkg = _allPackages.FirstOrDefault(p => string.Equals(p.Id, appId, StringComparison.OrdinalIgnoreCase));
        if (pkg is null) return;

        _selectedVersionByApp[appId] = version;
        var baseDir = OutputDirPath;
        var installDir = Path.Combine(baseDir, pkg.Id, version);
        if (!Directory.Exists(installDir))
        {
            AppendLog("ERROR",
                $"{pkg.Name} v{version} is not extracted at {installDir} yet. Please download it first.",
                $"{pkg.Name} v{version} belum diekstrak ke {installDir}. Silakan unduh terlebih dahulu.");
            return;
        }

        try
        {
            var binDir = ArchiveService.ResolveBinDir(installDir, pkg.BinSubdir, pkg.Binary);
            await Task.Run(() => PathManagerService.SetAppPath(baseDir, pkg.Id, binDir));

            AppendLog("OK",
                $"User PATH (HKCU\\Environment) updated: {pkg.Name} -> {binDir}",
                $"User PATH (HKCU\\Environment) diperbarui: {pkg.Name} -> {binDir}");
            AppendLog("INFO",
                "WM_SETTINGCHANGE broadcast sent. Open a new terminal (CMD/PowerShell) to use this version.",
                "Sinyal WM_SETTINGCHANGE terkirim. Buka terminal baru (CMD/PowerShell) untuk menggunakan versi ini.");

            var conflict = await Task.Run(() => PathManagerService.DetectBinaryConflict(pkg.Binary, binDir));
            if (conflict is not null)
            {
                AppendLog("WARN",
                    $"PATH conflict detected in {conflict.Scope}: {conflict.FullPath} takes higher priority in Windows!",
                    $"Konflik PATH terdeteksi di {conflict.Scope}: {conflict.FullPath} lebih diprioritaskan oleh Windows!");
            }

            ToolsService.InvalidateStatusCache();
            await RefreshRuntimeDashboardAsync(probeSizes: false);
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", ex.Message, ex.Message);
        }
    }

    private async Task RemoveFromPathAsync(string appId)
    {
        try
        {
            var removed = await Task.Run(() => PathManagerService.RemoveAppPath(OutputDirPath, appId));
            if (removed)
            {
                AppendLog("OK",
                    $"PATH entry for {appId} removed from User PATH (WM_SETTINGCHANGE sent).",
                    $"Entry PATH untuk {appId} telah dihapus dari User PATH (WM_SETTINGCHANGE terkirim).");
            }
            else
            {
                AppendLog("INFO",
                    $"No active PATH entry found for {appId}.",
                    $"Tidak ada entry PATH aktif untuk {appId}.");
            }
            ToolsService.InvalidateStatusCache();
            await RefreshRuntimeDashboardAsync(probeSizes: false);
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", ex.Message, ex.Message);
        }
    }

    private async Task DeleteInstalledVersionAsync(string appId, string version)
    {
        try
        {
            var baseDir = OutputDirPath;
            var activeMap = await Task.Run(() => PathManagerService.ActiveVersions(baseDir));
            if (activeMap.TryGetValue(appId, out var activeVer) &&
                string.Equals(activeVer, version, StringComparison.OrdinalIgnoreCase))
            {
                await Task.Run(() => PathManagerService.RemoveAppPath(baseDir, appId));
                AppendLog("INFO",
                    $"Removing {appId} v{version} from User PATH before deleting folder...",
                    $"Menonaktifkan {appId} v{version} dari User PATH sebelum menghapus folder...");
            }

            var targetDir = Path.Combine(baseDir, appId, version);
            await Task.Run(() => ArchiveService.DeleteDirectoryRobust(targetDir));
            AppendLog("OK", $"Folder {targetDir} deleted.", $"Folder {targetDir} berhasil dihapus.");

            ToolsService.InvalidateStatusCache();
            await RefreshRuntimeDashboardAsync(probeSizes: false);
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", $"Failed to delete {appId} v{version}: {ex.Message}", $"Gagal menghapus {appId} v{version}: {ex.Message}");
        }
    }

    private Task RunToolActionAsync(string toolId, string mode, string? variant = null)
    {
        var toolItem = _allToolItems.FirstOrDefault(t => string.Equals(t.Id, toolId, StringComparison.OrdinalIgnoreCase));
        var effectiveVariant = !string.IsNullOrWhiteSpace(variant) ? variant : toolItem?.SelectedVariant?.Key;
        var toolName = toolItem?.Name ?? toolId;
        if (string.Equals(toolId, "vsbuildtools", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(effectiveVariant))
        {
            toolName = ToolsService.ResolveVsBuildToolsSpec(effectiveVariant).DisplayName;
        }

        if (GuardRequiresAdmin(toolName, RequiresElevationForTool(toolId)))
        {
            return Task.CompletedTask;
        }

        if (!string.IsNullOrWhiteSpace(effectiveVariant))
        {
            _selectedToolVariantById[toolId] = effectiveVariant;
        }

        var opLabel = CapitalizeMode(mode);
        var queueKey = string.IsNullOrWhiteSpace(effectiveVariant)
            ? $"tool:{toolId}:{mode}"
            : $"tool:{toolId}:{effectiveVariant}:{mode}";
        EnqueueOperation(
            queueKey,
            toolName,
            opLabel,
            async (onProg, ct) =>
            {
                var logLabel = string.IsNullOrWhiteSpace(effectiveVariant) ? toolId : $"{toolId} ({effectiveVariant})";
                AppendLog("INFO", $"Starting tool {logLabel} ({mode})...", $"Menjalankan {mode} tool {logLabel}...");
                await ToolsService.InstallToolAsync(
                    toolId,
                    mode,
                    OutputDirPath,
                    AppendLog,
                    onProg,
                    ct,
                    effectiveVariant,
                    CurrentCargoOptions()).ConfigureAwait(false);
                AppendLog("OK", $"Tool {logLabel} ({mode}) finished.", $"Proses {mode} pada tool {logLabel} selesai.");
                return "runtime";
            },
            iconBitmap: toolItem?.IconBitmap,
            iconManager: "pkgmgr",
            iconId: toolId);
        return Task.CompletedTask;
    }

    private async Task AddCustomDirToPathAsync(string dir)
    {
        try
        {
            var added = await Task.Run(() => PathManagerService.AddDirToUserPath(dir));
            if (added)
            {
                AppendLog("OK",
                    $"Added directory to User PATH (HKCU\\Environment): {dir}",
                    $"Direktori ditambahkan ke User PATH (HKCU\\Environment): {dir}");
            }
            else
            {
                AppendLog("INFO",
                    $"Directory is already in User PATH: {dir}",
                    $"Direktori sudah ada di User PATH: {dir}");
            }
            ToolsService.InvalidateStatusCache();
            await RefreshRuntimeDashboardAsync(probeSizes: false);
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", ex.Message, ex.Message);
        }
    }

    private async Task MoveUserPathEntryAsync(int index, int delta)
    {
        try
        {
            await Task.Run(() => PathManagerService.MoveUserPathEntry(index, delta));
            var dirEn = delta > 0 ? "down" : "up";
            var dirId = delta > 0 ? "ke bawah" : "ke atas";
            AppendLog("OK",
                $"Moved User PATH entry #{index + 1} {dirEn} (priority updated).",
                $"Urutan User PATH #{index + 1} digeser {dirId} (prioritas diperbarui).");
            await RefreshRuntimeDashboardAsync(probeSizes: false);
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", ex.Message, ex.Message);
        }
    }

    private Task OpenUserPathDirAsync(string rawDir)
    {
        var target = PathManagerService.ExpandPathEntry(rawDir);
        if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target))
        {
            AppendLog("ERROR", $"Folder not found on disk: {target}", $"Folder tidak ditemukan di disk: {target}");
            return Task.CompletedTask;
        }
        AppendLog("CMD", $"explorer.exe {target}", $"explorer.exe {target}");
        OpenExistingPath(target);
        return Task.CompletedTask;
    }

    private async Task RemoveUserPathEntryAsync(int index, string rawPath)
    {
        try
        {
            await Task.Run(() => PathManagerService.RemoveUserPathEntry(index, rawPath));
            AppendLog("OK",
                $"Removed from User PATH (HKCU\\Environment): {rawPath}",
                $"Dihapus dari User PATH (HKCU\\Environment): {rawPath}");
            ToolsService.InvalidateStatusCache();
            await RefreshRuntimeDashboardAsync(probeSizes: false);
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", ex.Message, ex.Message);
        }
    }

    // --- Dashboard Snapshot & Catalog Logic ---

    private void LoadConfigurations(bool initialLoad, bool silent = false)
    {
        var pkgPath = PackagesConfigService.EnsureConfig(_appDir);
        var essPath = EssentialsConfigService.EnsureConfig(_appDir);
        var ignPath = IgnoredConfigService.EnsureConfig(_appDir);

        var (pkgs, pkgWarn) = PackagesConfigService.ParseFile(pkgPath);
        var (ess, essWarn) = EssentialsConfigService.ParseFile(essPath);
        var (ign, ignMap) = IgnoredConfigService.ParseFile(ignPath);

        _allPackages = pkgs;
        _allEssentials = ess;
        _ignoredList = ign;
        _ignoredMap = ignMap;

        CountAllPackages = pkgs.Count;
        CountCorePackages = pkgs.Count(p => p.Category == "core");
        CountStackPackages = pkgs.Count(p => p.Category == "stack");

        CountAllEssentials = ess.Count;
        CountBrowsers = ess.Count(a => a.Category == "browsers");
        CountUtilities = ess.Count(a => a.Category == "utilities");
        CountEditors = ess.Count(a => a.Category == "editors");
        CountOffice = ess.Count(a => a.Category == "office");
        CountChat = ess.Count(a => a.Category == "chat");
        CountDownloaders = ess.Count(a => a.Category == "downloaders");
        CountIgnored = ign.Count;

        foreach (var w in pkgWarn.Concat(essWarn))
        {
            AppendLog("WARN", w, w);
        }

        if (!silent)
        {
            if (initialLoad)
            {
                AppendLog(
                    "INFO",
                    $"UniDevUI v{AppVersion} ready (Avalonia Native, zero WebView2). Loaded {pkgs.Count} packages and {ess.Count} essentials from {ConfigDirPath}.",
                    $"UniDevUI v{AppVersion} siap (Avalonia Native, tanpa WebView2). Memuat {pkgs.Count} paket dan {ess.Count} aplikasi pilihan dari {ConfigDirPath}.");
            }
            else
            {
                AppendLog(
                    "OK",
                    $"Reloaded configs: {pkgs.Count} packages, {ess.Count} essentials, {ign.Count} ignored entries.",
                    $"Konfigurasi dimuat ulang: {pkgs.Count} paket, {ess.Count} aplikasi, {ign.Count} entri diabaikan.");
            }
        }
    }

    private async Task RefreshWindowsAppsCatalogAsync(bool syncIcons)
    {
        var seq = Interlocked.Increment(ref _catalogVersion);
        await Dispatcher.UIThread.InvokeAsync(() => IsScanningCatalog = true);

        try
        {
            if (syncIcons)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var updated = await IconDatabaseService.Default.EnsureSyncedAsync(_iconCachePath).ConfigureAwait(false);
                        if (updated && seq == Volatile.Read(ref _catalogVersion))
                        {
                            AppIconCacheService.Default.InvalidatePackageCache();
                            await RebuildCatalogViewsAsync().ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        AppendLog("WARN", $"Icon sync failed: {ex.Message}", $"Sinkronisasi ikon gagal: {ex.Message}");
                    }
                });
            }

            var baseDir = OutputDirPath;
            var envTask = WingetService.CheckEnvironmentAsync();
            var regTask = Task.Run(WingetService.QueryRegistryUninstallApps);
            var pkgMgrTask = PackageManagerHubService.QueryAllInstalledAsync(baseDir);
            var wingetListTask = !string.IsNullOrEmpty(ToolsService.FindWingetExe())
                ? WingetService.QueryInstalledEntriesAsync()
                : Task.FromResult((
                    new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase),
                    new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase),
                    new List<WingetTableRow>()));

            await Task.WhenAll(envTask, regTask, pkgMgrTask, wingetListTask).ConfigureAwait(false);
            var env = await envTask.ConfigureAwait(false);
            var regApps = await regTask.ConfigureAwait(false);
            var (pkgEnvs, pkgRows) = await pkgMgrTask.ConfigureAwait(false);

            var byId = new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase);
            var byName = new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase);
            var wingetRows = new List<WingetTableRow>();
            if (env.WingetAvailable)
            {
                (byId, byName, wingetRows) = await wingetListTask.ConfigureAwait(false);
                WingetService.EnrichUnknownVersionsFromRegistry(wingetRows, regApps);
            }

            if (seq != Volatile.Read(ref _catalogVersion))
            {
                return;
            }

            _wingetEnv = env;
            _regApps = regApps;
            _wingetById = byId;
            _wingetByName = byName;
            _wingetRows = wingetRows;
            _pkgMgrEnvs = pkgEnvs;
            _pkgMgrRows = pkgRows;
            AppIconCacheService.Default.UpdateSystemIconCatalog(regApps);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                IsWingetAvailable = env.WingetAvailable;
                WingetVersionText = env.WingetVersion;
                IsAdmin = env.IsAdmin;
            });

            await RebuildCatalogViewsAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppendLog("WARN", $"Catalog scan error: {ex.Message}", $"Pemindaian katalog gagal: {ex.Message}");
        }
        finally
        {
            if (seq == Volatile.Read(ref _catalogVersion))
            {
                await Dispatcher.UIThread.InvokeAsync(() => IsScanningCatalog = false);
            }
        }
    }

    private async Task RebuildCatalogViewsAsync()
    {
        var essentialsSnap = _allEssentials.ToList();
        var byId = _wingetById;
        var regApps = _regApps;
        var wingetRows = _wingetRows;
        var pkgRows = _pkgMgrRows;
        var ignoredList = _ignoredList.ToList();
        var ignoredMap = new Dictionary<string, IgnoredApp>(_ignoredMap, StringComparer.OrdinalIgnoreCase);
        var now = DateTimeOffset.Now;

        var curatedByWingetId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in essentialsSnap)
        {
            if (!string.IsNullOrWhiteSpace(e.WingetId))
            {
                curatedByWingetId.TryAdd(e.WingetId.Trim(), e.Id);
            }
        }

        var essVms = new List<EssentialAppItemViewModel>(essentialsSnap.Count);
        foreach (var item in essentialsSnap)
        {
            var wKey = (item.WingetId ?? string.Empty).Trim();
            ignoredMap.TryGetValue(wKey, out var ignEntry);
            var match = WingetService.MatchInstalledEssential(item, byId, regApps, wingetRows);

            var installed = match.Installed;
            var installedVer = match.InstalledVer;
            var availVer = match.AvailableVer;
            var hasUpdate = !string.IsNullOrWhiteSpace(availVer);
            var matchedBy = installed ? WingetService.DescribeDetectionSource(match.MatchedVia) : string.Empty;

            var pauseUntil = IgnoredConfigService.IsPausedActive(ignEntry, now) ? ignEntry!.PauseUntil : string.Empty;
            var (fullIgnored, verSkipped) = IgnoredConfigService.EvaluatePolicy(ignEntry, ignEntry is not null, availVer, now);

            var skippedVer = string.Empty;
            var versionStatus = string.Empty;
            var updateIgnored = false;
            if (installed)
            {
                if (fullIgnored)
                {
                    updateIgnored = true;
                    hasUpdate = false;
                    versionStatus = "ignored";
                }
                else if (verSkipped)
                {
                    skippedVer = ignEntry?.SkippedVersion ?? string.Empty;
                    hasUpdate = false;
                    versionStatus = "uptodate";
                }
                else if (hasUpdate)
                {
                    versionStatus = "outdated";
                }
                else if (string.IsNullOrEmpty(installedVer))
                {
                    versionStatus = "detected";
                }
                else if (!match.ExactWinget && !string.IsNullOrEmpty(availVer) &&
                         PathManagerService.CompareSemver(installedVer, availVer) > 0)
                {
                    versionStatus = "ahead";
                }
                else
                {
                    versionStatus = "uptodate";
                }
            }
            else if (fullIgnored)
            {
                updateIgnored = true;
                versionStatus = "ignored";
            }

            var selected = !installed && _batchSelectedIds.Contains(item.Id);
            essVms.Add(new EssentialAppItemViewModel(
                item,
                installed,
                installedVer,
                availVer,
                hasUpdate,
                updateIgnored,
                skippedVer,
                pauseUntil,
                versionStatus,
                matchedBy,
                IsBusy,
                selected,
                L,
                RunEssentialActionAsync,
                ShowPackageDetailsAsync,
                OnEssentialBatchSelectionChanged,
                IconDatabaseService.Default.Lookup(PackageManagerHubService.ManagerWinget, item.WingetId, item.Name).Icon));
        }

        var installedVms = BuildInstalledAppViewModels(wingetRows, pkgRows, ignoredList, ignoredMap, curatedByWingetId, now);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _allEssentialItems = essVms;
            _allInstalledItems = installedVms;
            BatchSelectedCount = _allEssentialItems.Count(e => e.IsSelectedForBatch);
            UpdateInstalledCounters();
            ApplyFilter();
        });
    }

    private static bool IsInstalledCatalogItem(InstalledAppItemViewModel item) =>
        !item.Ignored || !string.IsNullOrEmpty(item.InstalledVer);

    private void UpdateInstalledCounters()
    {
        CountUpdatesAvailable = _allInstalledItems.Count(i => !i.Ignored && i.HasUpdate);
        CountInstalledTotal = _allInstalledItems.Count(IsInstalledCatalogItem);
        CountUserInstalledApps = _allInstalledItems.Count(i => IsInstalledCatalogItem(i) && !i.IsWindowsBuiltIn);
        CountWindowsBuiltInApps = _allInstalledItems.Count(i => IsInstalledCatalogItem(i) && i.IsWindowsBuiltIn);
        CountIgnoredOnly = _allInstalledItems.Count(i => i.Ignored || i.HasPauseBadge || i.HasSkippedBadge);
    }

    private List<InstalledAppItemViewModel> BuildInstalledAppViewModels(
        IReadOnlyList<WingetTableRow> rows,
        IReadOnlyList<PackageEntry> pkgRows,
        IReadOnlyList<IgnoredApp> ignoredList,
        IReadOnlyDictionary<string, IgnoredApp> ignoredMap,
        IReadOnlyDictionary<string, string> curatedByWingetId,
        DateTimeOffset now)
    {
        var output = new List<InstalledAppItemViewModel>(rows.Count + pkgRows.Count + ignoredList.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool TryLookupIgnored(string mgr, string id, out IgnoredApp? entry)
        {
            var k1 = PackageManagerHubService.IgnoreKey(mgr, id);
            if (ignoredMap.TryGetValue(k1, out entry)) return true;
            if (PackageManagerHubService.NormalizeManager(mgr) == PackageManagerHubService.ManagerWinget &&
                ignoredMap.TryGetValue(id.Trim(), out entry))
            {
                return true;
            }
            entry = null;
            return false;
        }

        foreach (var r in rows)
        {
            var id = r.Id.Trim();
            if (string.IsNullOrEmpty(id)) continue;
            if (!seen.Add($"winget:{id}")) continue;

            var avail = r.Available.Trim();
            var hasIgn = TryLookupIgnored(PackageManagerHubService.ManagerWinget, id, out var ignEntry);
            var pauseUntil = IgnoredConfigService.IsPausedActive(ignEntry, now) ? ignEntry!.PauseUntil : string.Empty;
            var (fullIgn, verSkipped) = IgnoredConfigService.EvaluatePolicy(ignEntry, hasIgn, avail, now);
            var skipVer = verSkipped && !string.IsNullOrWhiteSpace(ignEntry?.SkippedVersion) ? ignEntry!.SkippedVersion : string.Empty;
            var manageable = WingetService.IsManageableWingetId(id);
            var pinnedCurated = curatedByWingetId.ContainsKey(id);

            output.Add(new InstalledAppItemViewModel(
                PackageManagerHubService.ManagerWinget,
                id,
                r.Name,
                WingetService.CleanInstalledVersion(r.Version),
                avail,
                r.Source.Trim(),
                string.Empty,
                !string.IsNullOrEmpty(avail) && !fullIgn && !verSkipped,
                fullIgn,
                skipVer,
                pauseUntil,
                fullIgn && (ignEntry?.WingetPinned ?? false),
                ignEntry?.Reason ?? string.Empty,
                manageable,
                manageable,
                manageable,
                pinnedCurated,
                IsBusy,
                L,
                RunPackageActionAsync,
                SkipInstalledVersionAsync,
                PauseInstalledApp7dAsync,
                IgnoreInstalledAppAsync,
                RestoreInstalledAppAsync,
                ShowPackageDetailsAsync,
                !string.IsNullOrWhiteSpace(r.IconUrl)
                    ? r.IconUrl
                    : IconDatabaseService.Default.Lookup(PackageManagerHubService.ManagerWinget, id, r.Name).Icon,
                !fullIgn && !verSkipped && !string.IsNullOrEmpty(avail) && manageable && _selectedUpdateKeys.Contains($"{PackageManagerHubService.ManagerWinget}:{id}"),
                OnInstalledUpdateSelectionChanged,
                WingetService.IsWindowsBuiltInApp(PackageManagerHubService.ManagerWinget, id, r.Name, r.Source)));
        }

        foreach (var p in pkgRows)
        {
            var mgr = PackageManagerHubService.NormalizeManager(p.Manager);
            var id = p.Id.Trim();
            if (string.IsNullOrEmpty(mgr) || string.IsNullOrEmpty(id)) continue;
            if (!seen.Add($"{mgr}:{id}")) continue;

            var avail = p.AvailableVer.Trim();
            var hasIgn = TryLookupIgnored(mgr, id, out var ignEntry);
            var pauseUntil = IgnoredConfigService.IsPausedActive(ignEntry, now) ? ignEntry!.PauseUntil : string.Empty;
            var (fullIgn, verSkipped) = IgnoredConfigService.EvaluatePolicy(ignEntry, hasIgn, avail, now);
            var skipVer = verSkipped && !string.IsNullOrWhiteSpace(ignEntry?.SkippedVersion) ? ignEntry!.SkippedVersion : string.Empty;

            output.Add(new InstalledAppItemViewModel(
                mgr,
                id,
                PackageManagerHubService.FormatDisplayName(id, p.Name),
                p.Version.Trim(),
                avail,
                p.Source.Trim(),
                p.Description.Trim(),
                p.HasUpdate && !string.IsNullOrEmpty(avail) && !fullIgn && !verSkipped,
                fullIgn,
                skipVer,
                pauseUntil,
                false,
                ignEntry?.Reason ?? string.Empty,
                false,
                true,
                !PackageManagerHubService.IsCoreProtectedPackage(mgr, id),
                false,
                IsBusy,
                L,
                RunPackageActionAsync,
                SkipInstalledVersionAsync,
                PauseInstalledApp7dAsync,
                IgnoreInstalledAppAsync,
                RestoreInstalledAppAsync,
                ShowPackageDetailsAsync,
                !string.IsNullOrWhiteSpace(p.IconUrl)
                    ? p.IconUrl
                    : IconDatabaseService.Default.Lookup(mgr, id, p.Name).Icon,
                !fullIgn && !verSkipped && p.HasUpdate && !string.IsNullOrEmpty(avail) && _selectedUpdateKeys.Contains($"{mgr}:{id}"),
                OnInstalledUpdateSelectionChanged));
        }

        foreach (var ig in ignoredList)
        {
            if (!string.IsNullOrWhiteSpace(ig.SkippedVersion) || !string.IsNullOrWhiteSpace(ig.PauseUntil)) continue;
            var (mgr, rawId) = PackageManagerHubService.SplitIgnoreKey(ig.Id, ig.Source);
            if (string.IsNullOrEmpty(rawId)) continue;
            if (!seen.Add($"{mgr}:{rawId}")) continue;

            var manageable = mgr == PackageManagerHubService.ManagerWinget && WingetService.IsManageableWingetId(rawId);
            var pinnedCurated = mgr == PackageManagerHubService.ManagerWinget && curatedByWingetId.ContainsKey(rawId);

            output.Add(new InstalledAppItemViewModel(
                mgr,
                rawId,
                ig.Name,
                string.Empty,
                string.Empty,
                ig.Source,
                string.Empty,
                false,
                true,
                string.Empty,
                string.Empty,
                ig.WingetPinned,
                ig.Reason,
                manageable,
                manageable || mgr != PackageManagerHubService.ManagerWinget,
                manageable || (mgr != PackageManagerHubService.ManagerWinget && !PackageManagerHubService.IsCoreProtectedPackage(mgr, rawId)),
                pinnedCurated,
                IsBusy,
                L,
                RunPackageActionAsync,
                SkipInstalledVersionAsync,
                PauseInstalledApp7dAsync,
                IgnoreInstalledAppAsync,
                RestoreInstalledAppAsync,
                ShowPackageDetailsAsync,
                IconDatabaseService.Default.Lookup(mgr, rawId, ig.Name).Icon,
                false,
                OnInstalledUpdateSelectionChanged,
                WingetService.IsWindowsBuiltInApp(mgr, rawId, ig.Name, ig.Source)));
        }

        output.Sort((a, b) =>
        {
            if (a.Ignored != b.Ignored) return a.Ignored ? 1 : -1;
            if (a.HasUpdate != b.HasUpdate) return b.HasUpdate.CompareTo(a.HasUpdate);
            var aManage = a.ManagedByWinget || a.Manager != PackageManagerHubService.ManagerWinget;
            var bManage = b.ManagedByWinget || b.Manager != PackageManagerHubService.ManagerWinget;
            if (aManage != bManage) return bManage.CompareTo(aManage);
            var nameCmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return nameCmp != 0 ? nameCmp : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
        });

        return output;
    }

    private List<SearchResultItemViewModel> ToSearchItemVms(
        IReadOnlyList<PackageEntry> rows,
        string sourceGroup,
        IReadOnlyList<string> targetManagers) =>
        rows.Select(r => new SearchResultItemViewModel(
            r.Manager,
            sourceGroup,
            r.Id,
            r.Name,
            r.Version,
            r.Source,
            r.Description,
            r.Installed,
            r.InstalledVer,
            r.AvailableVer,
            r.HasUpdate,
            string.Empty,
            targetManagers,
            IsBusy,
            L,
            RunPackageActionAsync,
            PinSearchResultToEssentialsAsync,
            ShowPackageDetailsAsync,
            !string.IsNullOrWhiteSpace(r.IconUrl)
                ? r.IconUrl
                : IconDatabaseService.Default.Lookup(r.Manager, r.Id, r.Name).Icon,
            r.Homepage)).ToList();

    private void OnEssentialBatchSelectionChanged()
    {
        _batchSelectedIds.Clear();
        foreach (var item in _allEssentialItems)
        {
            if (item.IsSelectedForBatch && !item.Installed)
            {
                _batchSelectedIds.Add(item.Id);
            }
        }
        BatchSelectedCount = _batchSelectedIds.Count;
    }

    private void OnInstalledUpdateSelectionChanged()
    {
        if (_suppressUpdateSelectionSync)
        {
            return;
        }
        SyncUpdateSelectionFlags();
    }

    private void SyncUpdateSelectionFlags()
    {
        _selectedUpdateKeys.Clear();
        foreach (var item in _allInstalledItems)
        {
            if (item.IsSelectedForUpdate && item.CanSelectForUpdate)
            {
                _selectedUpdateKeys.Add(item.SelectionKey);
            }
        }
        UpdateSelectedCount = _selectedUpdateKeys.Count;

        var visibleSelectable = FilteredInstalledApps.Where(i => i.CanSelectForUpdate).ToList();
        IsAllVisibleUpdatesSelected = visibleSelectable.Count > 0 && visibleSelectable.All(i => i.IsSelectedForUpdate);
        OnPropertyChanged(nameof(ShowUpdateSelectAllCheckbox));
    }

    private async Task RefreshRuntimeDashboardAsync(bool probeSizes)
    {
        var seq = Interlocked.Increment(ref _refreshVersion);
        var packagesSnapshot = _allPackages.ToList();
        var baseDir = OutputDirPath;

        try
        {
            var pkgItems = await Task.Run(() => BuildRuntimePackageItemsAsync(packagesSnapshot, baseDir)).ConfigureAwait(false);
            var toolStatuses = await ToolsService.ListToolStatusesAsync(baseDir).ConfigureAwait(false);
            var pathEntries = await Task.Run(() => PathManagerService.InspectUserPathEntries(baseDir)).ConfigureAwait(false);

            foreach (var t in toolStatuses)
            {
                if (t.Id == "vsbuildtools")
                {
                    foreach (var v in t.Variants)
                    {
                        var vUrl = ToolsService.ResolveVsBuildToolsSpec(v.Key).BootstrapUrl;
                        if (_urlSizes.TryGetValue(vUrl, out var vSz))
                        {
                            v.DownloadSize = vSz;
                        }
                    }

                    var defUrl = ToolsService.ResolveVsBuildToolsSpec(t.DefaultVariant).BootstrapUrl;
                    if (_urlSizes.TryGetValue(defUrl, out var vsSz))
                    {
                        t.DownloadSize = vsSz;
                    }
                }
            }

            if (seq != Volatile.Read(ref _refreshVersion)) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (seq != Volatile.Read(ref _refreshVersion)) return;

                foreach (var old in _allPackageItems)
                {
                    if (old.SelectedVersion is not null)
                    {
                        _selectedVersionByApp[old.Id] = old.SelectedVersion.Version;
                    }
                }

                foreach (var oldTool in _allToolItems)
                {
                    if (oldTool.SelectedVariant is not null)
                    {
                        _selectedToolVariantById[oldTool.Id] = oldTool.SelectedVariant.Key;
                    }
                }

                _allPackageItems = pkgItems;
                _allToolItems = toolStatuses
                    .Select(st =>
                    {
                        _selectedToolVariantById.TryGetValue(st.Id, out var savedVariant);
                        return new ToolItemViewModel(st, IsBusy, L, RunToolActionAsync, AddCustomDirToPathAsync, savedVariant);
                    })
                    .ToList();
                _allUserPathItems = pathEntries
                    .Select(e => new UserPathEntryViewModel(
                        e,
                        pathEntries.Count,
                        !string.IsNullOrWhiteSpace(SearchQuery),
                        IsBusy,
                        L,
                        MoveUserPathEntryAsync,
                        OpenUserPathDirAsync,
                        RemoveUserPathEntryAsync))
                    .ToList();

                CountActiveRuntimes = _allPackageItems.Count(p => p.IsActiveInPath);
                CountCliTools = _allToolItems.Count(t => t.Category is "cli" or "sdk");
                CountInstalledTools = _allToolItems.Count(t => t.Category is "cli" or "sdk" && t.Installed);
                CountPkgMgrs = _allToolItems.Count(t => t.Category == "pkgmgr");
                CountInstalledPkgMgrs = _allToolItems.Count(t => t.Category == "pkgmgr" && t.Installed);
                CountUserPaths = pathEntries.Count;
                UserPathIssueCount = pathEntries.Count(e => !e.Exists || e.Duplicate || PathManagerService.IsMalformedPathEntry(e.Path));
                UserPathCleanableCount = pathEntries.Count(e => e.Duplicate || PathManagerService.IsMalformedPathEntry(e.Path));
                OnPropertyChanged(nameof(UserPathCountText));
                OnPropertyChanged(nameof(ActiveRuntimesRatioText));
                OnPropertyChanged(nameof(InstalledPkgMgrRatioText));
                OnPropertyChanged(nameof(PathHealthSummary));

                ApplyFilter();
            });

            if (probeSizes)
            {
                FireAndForget(() => ProbeAndApplyMissingSizesAsync(packagesSnapshot, seq), "Size probe");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppendLog("WARN", $"Runtime dashboard refresh failed: {ex.Message}", $"Gagal menyegarkan dashboard runtime: {ex.Message}");
        }
    }

    private async Task ProbeAndApplyMissingSizesAsync(IReadOnlyList<AppPackage> packages, int expectedSeq)
    {
        try
        {
            var urls = packages.SelectMany(p => p.Versions.Select(v => v.Url))
                .Append(ToolsService.Vs2026BootstrapUrl)
                .Append(ToolsService.Vs2022BootstrapUrl);
            var discovered = await SizeProbeService.ProbeMissingSizesAsync(urls, _urlSizes).ConfigureAwait(false);
            if (discovered.Count == 0) return;

            foreach (var kv in discovered) _urlSizes[kv.Key] = kv.Value;
            SizeProbeService.SaveSizeCache(_sizeCachePath, _urlSizes);

            if (expectedSeq == Volatile.Read(ref _refreshVersion))
            {
                await RefreshRuntimeDashboardAsync(probeSizes: false).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppendLog("WARN", $"Size probe failed: {ex.Message}", $"Probe ukuran gagal: {ex.Message}");
        }
    }

    private async Task<List<RuntimePackageItemViewModel>> BuildRuntimePackageItemsAsync(
        IReadOnlyList<AppPackage> pkgs,
        string baseDir)
    {
        var activeMap = PathManagerService.ActiveVersions(baseDir);
        var built = new List<RuntimePackageItemViewModel>(pkgs.Count);

        var tasks = pkgs.Select(async pkg =>
        {
            activeMap.TryGetValue(pkg.Id, out var activeVer);
            activeVer ??= string.Empty;
            var activeDir = string.Empty;
            ConflictInfo? conflict = null;

            var versions = new List<RuntimeVersionOption>(pkg.Versions.Count);
            var seenVers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var v in pkg.Versions)
            {
                seenVers.Add(v.Version);
                var installDir = Path.Combine(baseDir, pkg.Id, v.Version);
                var installed = Directory.Exists(installDir);
                var isActive = !string.IsNullOrEmpty(activeVer) &&
                               string.Equals(activeVer, v.Version, StringComparison.OrdinalIgnoreCase);
                var binDir = installed ? ArchiveService.ResolveBinDir(installDir, pkg.BinSubdir, pkg.Binary) : string.Empty;
                if (isActive)
                {
                    activeDir = binDir;
                    if (!string.IsNullOrEmpty(pkg.Binary) && !string.IsNullOrEmpty(binDir))
                    {
                        conflict = PathManagerService.DetectBinaryConflict(pkg.Binary, binDir);
                    }
                }
                _urlSizes.TryGetValue(v.Url, out var dlSize);
                versions.Add(new RuntimeVersionOption
                {
                    Version = v.Version,
                    Url = v.Url,
                    DownloadSize = dlSize,
                    Installed = installed,
                    Active = isActive,
                    BinDir = binDir,
                });
            }

            var pkgDiskRoot = Path.Combine(baseDir, pkg.Id);
            if (Directory.Exists(pkgDiskRoot))
            {
                foreach (var dir in Directory.EnumerateDirectories(pkgDiskRoot))
                {
                    var ver = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(ver) || !seenVers.Add(ver)) continue;
                    var binDir = ArchiveService.ResolveBinDir(dir, pkg.BinSubdir, pkg.Binary);
                    var isActive = !string.IsNullOrEmpty(activeVer) &&
                                   string.Equals(activeVer, ver, StringComparison.OrdinalIgnoreCase);
                    if (isActive)
                    {
                        activeDir = binDir;
                        if (!string.IsNullOrEmpty(pkg.Binary) && !string.IsNullOrEmpty(binDir))
                        {
                            conflict = PathManagerService.DetectBinaryConflict(pkg.Binary, binDir);
                        }
                    }
                    versions.Add(new RuntimeVersionOption
                    {
                        Version = ver,
                        Url = string.Empty,
                        DownloadSize = 0,
                        Installed = true,
                        Active = isActive,
                        BinDir = binDir,
                    });
                }
            }

            var latestVer = string.Empty;
            foreach (var v in versions)
            {
                if (string.IsNullOrEmpty(latestVer) || PathManagerService.CompareSemver(v.Version, latestVer) > 0)
                {
                    latestVer = v.Version;
                }
            }

            var winActivePath = string.Empty;
            var winActiveScope = string.Empty;
            var winActiveVer = string.Empty;
            if (!string.IsNullOrWhiteSpace(pkg.Binary))
            {
                var (scope, fullPath) = PathManagerService.ResolveEffectiveBinary(pkg.Binary);
                if (!string.IsNullOrEmpty(fullPath))
                {
                    winActivePath = fullPath;
                    var appPrefix = PathManagerService.NormalizePath(pkgDiskRoot) + @"\";
                    if (PathManagerService.NormalizePath(fullPath).StartsWith(appPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        winActiveScope = "UniDevUI (User PATH)";
                        winActiveVer = !string.IsNullOrEmpty(activeVer)
                            ? activeVer
                            : await BinaryProbeService.ProbeBinaryVersionAsync(pkg.Id, fullPath).ConfigureAwait(false);
                    }
                    else
                    {
                        winActiveScope = scope;
                        winActiveVer = await BinaryProbeService.ProbeBinaryVersionAsync(pkg.Id, fullPath).ConfigureAwait(false);
                    }
                }
            }

            var branchPrefix = string.Empty;
            var branchLatestVer = string.Empty;
            var branchStatus = string.Empty;
            if (!string.IsNullOrEmpty(winActiveVer))
            {
                branchPrefix = PathManagerService.VersionBranchPrefix(pkg.Id, winActiveVer);
                if (!string.IsNullOrEmpty(branchPrefix))
                {
                    foreach (var v in versions)
                    {
                        if (PathManagerService.VersionBranchPrefix(pkg.Id, v.Version) == branchPrefix)
                        {
                            if (string.IsNullOrEmpty(branchLatestVer) ||
                                PathManagerService.CompareSemver(v.Version, branchLatestVer) > 0)
                            {
                                branchLatestVer = v.Version;
                            }
                        }
                    }
                    if (!string.IsNullOrEmpty(branchLatestVer))
                    {
                        var cmpBranch = PathManagerService.CompareSemver(winActiveVer, branchLatestVer);
                        branchStatus = cmpBranch switch
                        {
                            0 => "uptodate",
                            < 0 => "outdated",
                            _ => "ahead",
                        };
                    }
                }
            }

            var versionStatus = (winActivePath, winActiveVer, latestVer) switch
            {
                ("", _, _) => "not_installed",
                (_, "", _) or (_, _, "") => "unknown",
                _ => PathManagerService.CompareSemver(winActiveVer, latestVer) switch
                {
                    0 => "uptodate",
                    < 0 => "outdated",
                    _ => "ahead",
                }
            };

            _selectedVersionByApp.TryGetValue(pkg.Id, out var preferredVer);
            return new RuntimePackageItemViewModel(
                pkg,
                versions,
                activeVer,
                activeDir,
                latestVer,
                winActiveVer,
                winActivePath,
                winActiveScope,
                versionStatus,
                branchPrefix,
                branchLatestVer,
                branchStatus,
                conflict,
                preferredVer,
                IsBusy,
                L,
                DownloadAndInstallAsync,
                AddToPathAsync,
                RemoveFromPathAsync,
                DeleteInstalledVersionAsync);
        });

        built.AddRange(await Task.WhenAll(tasks).ConfigureAwait(false));
        return built;
    }

    private void ApplyFilter()
    {
        var prevRtId = SelectedRuntimePackage?.Id ?? _lastSelectedRuntimeId;
        var prevToolId = SelectedToolItem?.Id ?? _lastSelectedToolId;
        var prevEssId = SelectedEssentialItem?.Id ?? _lastSelectedEssentialId;
        var prevInstKey = SelectedInstalledItem is not null
            ? $"{SelectedInstalledItem.Manager}:{SelectedInstalledItem.Id}"
            : _lastSelectedInstalledKey;
        var prevSearchKey = SelectedSearchItem is not null
            ? $"{SelectedSearchItem.Manager}:{SelectedSearchItem.Id}"
            : _lastSelectedSearchKey;

        var q = (SearchQuery ?? string.Empty).Trim();
        var isFiltered = !string.IsNullOrEmpty(q);

        FilteredPackages.Clear();
        foreach (var pkg in _allPackageItems)
        {
            if (RuntimeCategory == "core" && pkg.Category != "core") continue;
            if (RuntimeCategory == "stack" && pkg.Category != "stack") continue;
            if (isFiltered &&
                !pkg.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !pkg.Id.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !pkg.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            FilteredPackages.Add(pkg);
        }

        FilteredCliTools.Clear();
        FilteredPkgMgrs.Clear();
        FilteredWorkspaceTools.Clear();
        foreach (var tool in _allToolItems)
        {
            if (isFiltered &&
                !tool.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !tool.Id.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !tool.Description.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !tool.CommandHint.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (tool.Category == "pkgmgr") FilteredPkgMgrs.Add(tool);
            else FilteredCliTools.Add(tool);

            if (ToolsSubFilter == "cli" && tool.Category == "pkgmgr") continue;
            if (ToolsSubFilter == "pkgmgr" && tool.Category != "pkgmgr") continue;
            FilteredWorkspaceTools.Add(tool);
        }

        FilteredUserPaths.Clear();
        foreach (var entry in _allUserPathItems)
        {
            entry.UpdateBusyState(IsBusy, isFiltered);
            if (isFiltered &&
                !entry.RawPath.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !entry.Expanded.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            FilteredUserPaths.Add(entry);
        }
        OnPropertyChanged(nameof(ShowEmptyUserPathMessage));

        FilteredEssentials.Clear();
        foreach (var app in _allEssentialItems)
        {
            if (EssentialCategory != "all" &&
                EssentialCategory != "installed" &&
                EssentialCategory != "search" &&
                !string.Equals(app.Category, EssentialCategory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (isFiltered &&
                !app.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !app.WingetId.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !app.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            FilteredEssentials.Add(app);
        }

        FilteredInstalledApps.Clear();
        var showUpdateCheckboxes = IsSectionUpdates;
        foreach (var item in _allInstalledItems)
        {
            item.ShowSelectionCheckbox = showUpdateCheckboxes;
            if (IsSectionInstalled)
            {
                if (!IsInstalledCatalogItem(item)) continue;
                if (InstalledOriginTab == "user" && item.IsWindowsBuiltIn) continue;
                if (InstalledOriginTab == "windows" && !item.IsWindowsBuiltIn) continue;
            }
            else
            {
                if (InstalledSubTab == "updates" && (item.Ignored || !item.HasUpdate)) continue;
                if (InstalledSubTab == "ignored" && !item.Ignored && !item.HasPauseBadge && !item.HasSkippedBadge) continue;
            }
            if (InstalledManagerFilter != "all" &&
                !string.Equals(item.Manager, InstalledManagerFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (isFiltered &&
                !item.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !item.Id.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !item.Manager.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            FilteredInstalledApps.Add(item);
        }
        OnPropertyChanged(nameof(ShowEmptyInstalledMessage));
        SyncUpdateSelectionFlags();

        FilteredSearchResults.Clear();
        var activeQ = (UnifiedSearchQuery ?? string.Empty).Trim();
        var matchingSearch = new List<SearchResultItemViewModel>();
        foreach (var item in _allSearchResults)
        {
            if (UnifiedSearchSourceFilter != "all" &&
                !string.Equals(item.SourceGroup, UnifiedSearchSourceFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (isFiltered &&
                !item.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !item.Id.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !item.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            matchingSearch.Add(item);
        }

        if (matchingSearch.Count > 1 && !string.IsNullOrEmpty(activeQ))
        {
            matchingSearch.Sort((a, b) =>
            {
                var sa = PackageManagerHubService.ComputeSearchRelevanceScore(a.Id, a.Name, a.Description, a.Manager, a.Installed, activeQ);
                var sb = PackageManagerHubService.ComputeSearchRelevanceScore(b.Id, b.Name, b.Description, b.Manager, b.Installed, activeQ);
                var cmp = sb.CompareTo(sa);
                if (cmp != 0) return cmp;
                var lenCmp = a.Name.Length.CompareTo(b.Name.Length);
                if (lenCmp != 0) return lenCmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        foreach (var item in matchingSearch)
        {
            FilteredSearchResults.Add(item);
        }
        OnPropertyChanged(nameof(ShowSearchEmptyPrompt));
        OnPropertyChanged(nameof(ShowSearchNoResults));
        EnsureValidSelections(prevRtId, prevToolId, prevEssId, prevInstKey, prevSearchKey);
    }

    private void EnsureValidSelections(
        string? prevRtId = null,
        string? prevToolId = null,
        string? prevEssId = null,
        string? prevInstKey = null,
        string? prevSearchKey = null)
    {
        prevRtId ??= SelectedRuntimePackage?.Id ?? _lastSelectedRuntimeId;
        SelectedRuntimePackage = FilteredPackages.FirstOrDefault(p => string.Equals(p.Id, prevRtId, StringComparison.OrdinalIgnoreCase))
            ?? FilteredPackages.FirstOrDefault();

        prevToolId ??= SelectedToolItem?.Id ?? _lastSelectedToolId;
        SelectedToolItem = FilteredWorkspaceTools.FirstOrDefault(t => string.Equals(t.Id, prevToolId, StringComparison.OrdinalIgnoreCase))
            ?? FilteredWorkspaceTools.FirstOrDefault();

        prevEssId ??= SelectedEssentialItem?.Id ?? _lastSelectedEssentialId;
        SelectedEssentialItem = FilteredEssentials.FirstOrDefault(e => string.Equals(e.Id, prevEssId, StringComparison.OrdinalIgnoreCase))
            ?? FilteredEssentials.FirstOrDefault();

        prevInstKey ??= SelectedInstalledItem is not null
            ? $"{SelectedInstalledItem.Manager}:{SelectedInstalledItem.Id}"
            : _lastSelectedInstalledKey;
        SelectedInstalledItem = FilteredInstalledApps.FirstOrDefault(i => string.Equals($"{i.Manager}:{i.Id}", prevInstKey, StringComparison.OrdinalIgnoreCase))
            ?? FilteredInstalledApps.FirstOrDefault();

        prevSearchKey ??= SelectedSearchItem is not null
            ? $"{SelectedSearchItem.Manager}:{SelectedSearchItem.Id}"
            : _lastSelectedSearchKey;
        SelectedSearchItem = FilteredSearchResults.FirstOrDefault(s => string.Equals($"{s.Manager}:{s.Id}", prevSearchKey, StringComparison.OrdinalIgnoreCase))
            ?? FilteredSearchResults.FirstOrDefault();

        NotifyInspectorVisibility();
    }

    private void ApplyOptimisticPackageMutation(string manager, string pkgId, string mode)
    {
        var normMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (normMode is not ("update" or "uninstall"))
        {
            return;
        }

        var mgr = PackageManagerHubService.NormalizeManager(manager);
        var id = (pkgId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(id))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            var idx = _allInstalledItems.FindIndex(i =>
                string.Equals(i.Manager, mgr, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(i.Id, id, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                return;
            }

            var item = _allInstalledItems[idx];
            _selectedUpdateKeys.Remove(item.SelectionKey);

            if (normMode == "update")
            {
                item.MarkOptimisticallyUpdated();
            }
            else if (normMode == "uninstall")
            {
                _allInstalledItems.RemoveAt(idx);
            }

            UpdateInstalledCounters();
            ApplyFilter();
            SyncUpdateSelectionFlags();
            NotifyTrayUpdateStatus(forceDesktopNotify: false);
        });
    }

    private void EnqueueOperation(
        string key,
        string title,
        string opLabel,
        Func<Action<ProgressEvent>, CancellationToken, Task<string>> workFunc,
        Bitmap? iconBitmap = null,
        string iconManager = "",
        string iconId = "",
        string iconUrl = "")
    {
        if (_disposed)
        {
            return;
        }

        lock (_queueLock)
        {
            if (_disposed)
            {
                return;
            }
            if (!_activeQueueKeys.Add(key))
            {
                AppendLog("INFO",
                    $"{title} ({opLabel}) is already in the queue.",
                    $"{title} ({opLabel}) sudah ada di dalam antrian.");
                return;
            }
        }

        var itemCts = new CancellationTokenSource();
        var vm = new QueueItemViewModel(
            key,
            title,
            opLabel,
            q => CancelQueuedItem(q, itemCts),
            iconBitmap,
            iconManager,
            iconId,
            iconUrl);
        vm.StatusText = $"{L.QueueWaiting} · {opLabel}";

        void EnqueueUi()
        {
            // Hindari memulai worker antrian baru jika ViewModel sudah di-dispose saat Dispatcher menjalankan callback.
            if (_disposed)
            {
                lock (_queueLock) { _activeQueueKeys.Remove(key); }
                try { itemCts.Dispose(); } catch { }
                return;
            }

            ActiveQueueItems.Add(vm);
            OnPropertyChanged(nameof(HasActiveQueue));
            OnPropertyChanged(nameof(QueueHeaderText));

            lock (_queueLock)
            {
                if (_disposed)
                {
                    _activeQueueKeys.Remove(key);
                    try { itemCts.Dispose(); } catch { }
                    return;
                }
                _pendingQueue.Enqueue(new PendingQueueWork(key, vm, itemCts, workFunc));
                if (!_queueWorkerRunning)
                {
                    _queueWorkerRunning = true;
                    FireAndForget(ProcessQueueLoopAsync, "Operation queue worker");
                }
            }
        }

        if (Dispatcher.UIThread.CheckAccess()) EnqueueUi();
        else Dispatcher.UIThread.Post(EnqueueUi);
    }

    private void CancelQueuedItem(QueueItemViewModel item, CancellationTokenSource cts)
    {
        try { cts.Cancel(); } catch { }
        if (item.IsQueued)
        {
            lock (_queueLock)
            {
                _activeQueueKeys.Remove(item.Key);
            }
            item.Status = "cancelled";
            item.StatusText = L.QueueCancelled;
            item.IsIndeterminate = false;
            _ = RemoveQueueItemAfterDelayAsync(item, 1200);
        }
    }

    private async Task ProcessQueueLoopAsync()
    {
        var needRuntimeRefresh = false;
        var needCatalogRefresh = false;

        try
        {
            while (true)
            {
                PendingQueueWork? next = null;
                lock (_queueLock)
                {
                    while (_pendingQueue.Count > 0)
                    {
                        var cand = _pendingQueue.Dequeue();
                        if (!cand.Cts.IsCancellationRequested && cand.Item.IsQueued)
                        {
                            next = cand;
                            break;
                        }
                        _activeQueueKeys.Remove(cand.Key);
                        cand.Cts.Dispose();
                    }

                    if (next is null)
                    {
                        _queueWorkerRunning = false;
                        break;
                    }
                }

                var current = next;
                if (_disposed)
                {
                    lock (_queueLock) { _activeQueueKeys.Remove(current.Key); }
                    try { current.Cts.Dispose(); } catch (ObjectDisposedException) { }
                    break;
                }

                try
                {
                    await _taskGate.WaitAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    lock (_queueLock) { _activeQueueKeys.Remove(current.Key); }
                    try { current.Cts.Dispose(); } catch (ObjectDisposedException) { }
                    break;
                }

                Volatile.Write(ref _activeTaskCts, current.Cts);

                try
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        IsBusy = true;
                        current.Item.Status = "running";
                        current.Item.StatusText = current.Item.OperationLabel;
                        current.Item.IsIndeterminate = true;
                    });

                    try
                    {
                        var scope = await current.ExecuteAsync(
                            ev => UpdateQueueItemProgress(current.Item, ev, current.Item.OperationLabel),
                            current.Cts.Token).ConfigureAwait(false);

                        if (scope == "runtime") needRuntimeRefresh = true;
                        else if (scope == "catalog") needCatalogRefresh = true;

                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            current.Item.Status = "done";
                            current.Item.Percent = 100;
                            current.Item.IsIndeterminate = false;
                            current.Item.StatusText = L.QueueDone;
                            current.Item.TransferText = string.Empty;
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        AppendLog("WARN", $"{current.Item.Title} cancelled.", $"{current.Item.Title} dibatalkan.");
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            current.Item.Status = "cancelled";
                            current.Item.IsIndeterminate = false;
                            current.Item.StatusText = L.QueueCancelled;
                        });
                    }
                    catch (Exception ex)
                    {
                        AppendLog("ERROR",
                            $"{current.Item.Title} failed: {ex.Message}",
                            $"{current.Item.Title} gagal: {ex.Message}");
                        await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            current.Item.Status = "failed";
                            current.Item.IsIndeterminate = false;
                            current.Item.StatusText = L.QueueFailed;
                        });
                    }
                    finally
                    {
                        Interlocked.CompareExchange(ref _activeTaskCts, null, current.Cts);
                        lock (_queueLock)
                        {
                            _activeQueueKeys.Remove(current.Key);
                        }
                        try { current.Cts.Dispose(); } catch (ObjectDisposedException) { }
                        _ = RemoveQueueItemAfterDelayAsync(current.Item, 2000);
                    }
                }
                finally
                {
                    try { _taskGate.Release(); } catch (ObjectDisposedException) { }
                }

                // Refresh between items when nothing else is waiting so status badges update cleanly
                bool hasMorePending;
                lock (_queueLock)
                {
                    hasMorePending = _pendingQueue.Count > 0;
                }
                if (!hasMorePending)
                {
                    if (needRuntimeRefresh)
                    {
                        needRuntimeRefresh = false;
                        await RefreshRuntimeDashboardAsync(probeSizes: false).ConfigureAwait(false);
                    }
                    if (needCatalogRefresh)
                    {
                        needCatalogRefresh = false;
                        await RefreshWindowsAppsCatalogAsync(syncIcons: false).ConfigureAwait(false);
                    }
                }
            }
        }
        finally
        {
            lock (_queueLock)
            {
                _queueWorkerRunning = false;
            }
            Dispatcher.UIThread.Post(() =>
            {
                IsBusy = false;
                IsProgressVisible = false;
                IsProgressIndeterminate = false;
                ProgressPercent = 0;
                ProgressStageText = string.Empty;
                ProgressDetailText = string.Empty;
                ProgressTransferText = string.Empty;
            });
        }
    }

    private void UpdateQueueItemProgress(QueueItemViewModel item, ProgressEvent ev, string defaultLabel)
    {
        var stageText = ev.Stage switch
        {
            "download" => L.StageDownloading,
            "extract" => L.StageExtracting,
            _ => L.StageInstalling,
        };
        var detail = string.IsNullOrWhiteSpace(ev.Detail) ? defaultLabel : ev.Detail;
        var transfer = string.Empty;
        if (ev.Stage == "download")
        {
            var dl = SizeProbeService.FormatBytes(ev.Downloaded);
            var tot = ev.Total > 0 ? SizeProbeService.FormatBytes(ev.Total) : "?";
            var spd = ev.SpeedBps > 0 ? $" · {SizeProbeService.FormatBytes((long)ev.SpeedBps)}/s" : string.Empty;
            transfer = $"{dl} / {tot}{spd}";
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (item.IsRunning)
            {
                item.StatusText = stageText;
                item.IsIndeterminate = ev.Percent < 0;
                item.Percent = ev.Percent < 0 ? 0 : Math.Clamp(ev.Percent, 0, 100);
                item.TransferText = transfer;
            }
            IsProgressVisible = true;
            IsProgressIndeterminate = ev.Percent < 0;
            ProgressPercent = ev.Percent < 0 ? 0 : Math.Clamp(ev.Percent, 0, 100);
            ProgressStageText = stageText;
            ProgressDetailText = detail;
            ProgressTransferText = transfer;
        });
    }

    private async Task RemoveQueueItemAfterDelayAsync(QueueItemViewModel item, int delayMs)
    {
        await Task.Delay(delayMs).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            ActiveQueueItems.Remove(item);
            OnPropertyChanged(nameof(HasActiveQueue));
            OnPropertyChanged(nameof(QueueHeaderText));
        });
    }

    private bool TryBeginTask(out CancellationToken ct)
    {
        if (_disposed)
        {
            ct = CancellationToken.None;
            return false;
        }

        bool acquired;
        try
        {
            acquired = _taskGate.Wait(0);
        }
        catch (ObjectDisposedException)
        {
            ct = CancellationToken.None;
            return false;
        }

        if (!acquired)
        {
            AppendLog("WARN",
                "Another task is currently running, wait for it to finish or click Cancel.",
                "Sedang ada proses lain yang berjalan, tunggu selesai atau klik Batal.");
            ct = CancellationToken.None;
            return false;
        }

        var cts = new CancellationTokenSource();
        Volatile.Write(ref _activeTaskCts, cts);
        ct = cts.Token;
        Dispatcher.UIThread.Post(() =>
        {
            IsBusy = true;
        });
        return true;
    }

    private void EndTask()
    {
        var cts = Interlocked.Exchange(ref _activeTaskCts, null);
        try { cts?.Dispose(); } catch (ObjectDisposedException) { }
        try { _taskGate.Release(); } catch (ObjectDisposedException) { }
        Dispatcher.UIThread.Post(() =>
        {
            IsBusy = false;
            IsProgressVisible = false;
            IsProgressIndeterminate = false;
            ProgressPercent = 0;
            ProgressStageText = string.Empty;
            ProgressDetailText = string.Empty;
            ProgressTransferText = string.Empty;
        });
    }

    private static string CapitalizeMode(string? mode)
    {
        var trimmed = (mode ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return "Action";
        }
        return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
    }

    private void FireAndForget(Func<Task> work, string context)
    {
        _ = RunSafeFireAndForgetAsync(work, context);
    }

    private async Task RunSafeFireAndForgetAsync(Func<Task> work, string context)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppendLog("WARN", $"{context}: {ex.Message}", $"{context}: {ex.Message}");
        }
    }

    private void SetProgress(string stage, double percent, string detail)
    {
        ReportProgress(new ProgressEvent(stage, percent, Detail: detail), detail);
    }

    private void ReportProgress(ProgressEvent ev, string defaultDetail)
    {
        var stageText = ev.Stage switch
        {
            "download" => L.StageDownloading,
            "extract" => L.StageExtracting,
            _ => L.StageInstalling,
        };
        var detail = string.IsNullOrWhiteSpace(ev.Detail) ? defaultDetail : ev.Detail;
        var transfer = string.Empty;
        if (ev.Stage == "download")
        {
            var dl = SizeProbeService.FormatBytes(ev.Downloaded);
            var tot = ev.Total > 0 ? SizeProbeService.FormatBytes(ev.Total) : "?";
            var spd = ev.SpeedBps > 0 ? $" · {SizeProbeService.FormatBytes((long)ev.SpeedBps)}/s" : string.Empty;
            transfer = $"{dl} / {tot}{spd}";
        }

        Dispatcher.UIThread.Post(() =>
        {
            IsProgressVisible = true;
            IsProgressIndeterminate = ev.Percent < 0;
            ProgressPercent = ev.Percent < 0 ? 0 : Math.Clamp(ev.Percent, 0, 100);
            ProgressStageText = stageText;
            ProgressDetailText = detail;
            ProgressTransferText = transfer;
        });
    }

    private void AppendLog(string level, string enMsg, string idMsg)
    {
        var entry = new TerminalLogEntry(DateTime.Now.ToString("HH:mm:ss"), level, enMsg, idMsg);
        void AddRow()
        {
            var row = new TerminalLogRow(entry, L.Language);
            TerminalLogs.Add(row);
            TerminalLogRow? removed = null;
            if (TerminalLogs.Count > 400)
            {
                removed = TerminalLogs[0];
                TerminalLogs.RemoveAt(0);
            }

            if (removed is not null && FilteredLogs.Count > 0 && ReferenceEquals(FilteredLogs[0], removed))
            {
                FilteredLogs.RemoveAt(0);
            }

            var q = (LogSearchQuery ?? string.Empty).Trim();
            var lvl = (LogLevelFilter ?? "all").Trim().ToLowerInvariant();
            if (MatchesLogFilter(row, q, lvl))
            {
                FilteredLogs.Add(row);
            }

            OnPropertyChanged(nameof(TerminalLogCount));
            OnPropertyChanged(nameof(TerminalStatusText));
        }

        if (Dispatcher.UIThread.CheckAccess()) AddRow();
        else Dispatcher.UIThread.Post(AddRow);
    }

    private static bool MatchesLogFilter(TerminalLogRow row, string q, string lvl)
    {
        var matchLvl = lvl switch
        {
            "info" => string.Equals(row.Level, "INFO", StringComparison.OrdinalIgnoreCase),
            "ok" => row.IsOk,
            "warn" => row.IsWarn,
            "error" => row.IsError,
            "cmd" => row.IsCmd,
            _ => true,
        };
        if (!matchLvl) return false;
        if (!string.IsNullOrEmpty(q) &&
            !row.Message.Contains(q, StringComparison.OrdinalIgnoreCase) &&
            !row.Level.Contains(q, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    private void RebuildFilteredLogs()
    {
        var q = (LogSearchQuery ?? string.Empty).Trim();
        var lvl = (LogLevelFilter ?? "all").Trim().ToLowerInvariant();

        FilteredLogs.Clear();
        foreach (var row in TerminalLogs)
        {
            if (MatchesLogFilter(row, q, lvl))
            {
                FilteredLogs.Add(row);
            }
        }
    }

    private bool RequiresElevationForTool(string toolId) =>
        string.Equals(toolId, "choco", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(toolId, "vsbuildtools", StringComparison.OrdinalIgnoreCase);

    private bool RequiresElevationFor(string manager, string pkgId, string mode)
    {
        if (string.Equals(manager, PackageManagerHubService.ManagerChoco, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (string.Equals(manager, PackageManagerHubService.ManagerWinget, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(mode, "show", StringComparison.OrdinalIgnoreCase))
        {
            var ess = _allEssentials.FirstOrDefault(e => string.Equals(e.WingetId, pkgId, StringComparison.OrdinalIgnoreCase));
            if (ess is { RequiresUac: true })
            {
                return true;
            }
        }
        return false;
    }

    private bool GuardRequiresAdmin(string appDisplayName, bool requiresUac)
    {
        if (!requiresUac || IsAdmin)
        {
            return false;
        }

        Dispatcher.UIThread.Post(() =>
        {
            UacModalAppName = appDisplayName;
            UacModalMessage = L.IsIndonesian
                ? $"'{appDisplayName}' memerlukan hak akses Administrator (UAC) untuk proses instalasi/pembaruan.\n\nRestart UniDevUI sekarang sebagai Administrator sebelum mengunduh dan memasang aplikasi ini?"
                : $"'{appDisplayName}' requires Administrator (UAC) privileges to install or update.\n\nRestart UniDevUI as Administrator before downloading and installing?";
            IsUacModalOpen = true;
        });

        AppendLog("WARN",
            $"Administrator required for {appDisplayName}. Waiting for UAC restart confirmation.",
            $"Memerlukan akses Administrator untuk {appDisplayName}. Menunggu konfirmasi restart UAC.");
        return true;
    }

    private void NotifyTrayUpdateStatus(bool forceDesktopNotify)
    {
        var pkgUpdates = CountUpdatesAvailable;
        var appUpdate = HasAppUpdateAvailable ? 1 : 0;
        var total = pkgUpdates + appUpdate;

        var parts = new List<string>(2);
        if (pkgUpdates > 0)
        {
            parts.Add(L.IsIndonesian
                ? $"{pkgUpdates} pembaruan paket siap diinstal"
                : $"{pkgUpdates} package update(s) available");
        }
        if (appUpdate > 0 && _latestAppUpdateInfo is not null)
        {
            parts.Add(L.IsIndonesian
                ? $"UniDevUI v{_latestAppUpdateInfo.LatestVersion} tersedia"
                : $"UniDevUI v{_latestAppUpdateInfo.LatestVersion} available");
        }

        var summary = parts.Count > 0 ? string.Join(" · ", parts) : string.Empty;
        var shouldToast = forceDesktopNotify || (total > 0 && total != _lastNotifiedUpdateTotal && IsWindowHiddenInTray?.Invoke() == true);
        if (total == 0)
        {
            _lastNotifiedUpdateTotal = 0;
        }
        else if (shouldToast)
        {
            _lastNotifiedUpdateTotal = total;
        }

        OnTrayUpdateStatusChanged?.Invoke(total, summary, shouldToast);
    }

    private void RestartBackgroundUpdateScheduler()
    {
        try { _bgSchedulerCts?.Cancel(); } catch { }
        try { _bgSchedulerCts?.Dispose(); } catch { }
        _bgSchedulerCts = null;

        var intervalMins = SelectedAutoCheckInterval?.Minutes ?? _settings.EffectiveAutoCheckMinutes();
        if (!AutoCheckUpdates || intervalMins <= 0)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _bgSchedulerCts = cts;
        var ct = cts.Token;

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(intervalMins));
            try
            {
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    if (IsBusy) continue;
                    try
                    {
                        await RefreshRuntimeDashboardAsync(probeSizes: false).ConfigureAwait(false);
                        await RefreshWindowsAppsCatalogAsync(syncIcons: false).ConfigureAwait(false);
                        await CheckAppUpdateInternalAsync(silent: true).ConfigureAwait(false);

                        var hiddenInTray = IsWindowHiddenInTray?.Invoke() == true;
                        await Dispatcher.UIThread.InvokeAsync(() => NotifyTrayUpdateStatus(forceDesktopNotify: hiddenInTray));
                    }
                    catch
                    {
                        // Background poll tick failure is non-fatal.
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, ct);
    }

    private void NotifyTabAndFilterProperties()
    {
        OnPropertyChanged(nameof(IsSectionDashboard));
        OnPropertyChanged(nameof(IsSectionRuntimes));
        OnPropertyChanged(nameof(IsSectionTools));
        OnPropertyChanged(nameof(IsSectionApps));
        OnPropertyChanged(nameof(IsSectionInstalled));
        OnPropertyChanged(nameof(IsSectionUpdates));
        OnPropertyChanged(nameof(IsSectionInstalledOrUpdates));
        OnPropertyChanged(nameof(ShowPrimaryUpdateAction));
        OnPropertyChanged(nameof(ShowClearUpdateSelection));
        OnPropertyChanged(nameof(InstalledSectionSearchPlaceholder));
        OnPropertyChanged(nameof(IsSectionSearch));
        OnPropertyChanged(nameof(IsSectionPath));
        OnPropertyChanged(nameof(IsSectionLogs));
        OnPropertyChanged(nameof(IsSectionSettings));
        OnPropertyChanged(nameof(IsToolsSubAll));
        OnPropertyChanged(nameof(IsToolsSubCli));
        OnPropertyChanged(nameof(IsToolsSubPkgMgr));
        OnPropertyChanged(nameof(ShowInspectorPane));
        OnPropertyChanged(nameof(ActiveBreadcrumb));
        OnPropertyChanged(nameof(IsRuntimesTab));
        OnPropertyChanged(nameof(IsEssentialsTab));
        OnPropertyChanged(nameof(IsRtAll));
        OnPropertyChanged(nameof(IsRtCore));
        OnPropertyChanged(nameof(IsRtStack));
        OnPropertyChanged(nameof(IsRtTools));
        OnPropertyChanged(nameof(IsRtPkgMgr));
        OnPropertyChanged(nameof(IsRtPath));
        OnPropertyChanged(nameof(IsEsAll));
        OnPropertyChanged(nameof(IsEsBrowsers));
        OnPropertyChanged(nameof(IsEsUtilities));
        OnPropertyChanged(nameof(IsEsEditors));
        OnPropertyChanged(nameof(IsEsOffice));
        OnPropertyChanged(nameof(IsEsChat));
        OnPropertyChanged(nameof(IsEsDownloaders));
        OnPropertyChanged(nameof(IsEsInstalled));
        OnPropertyChanged(nameof(IsEsSearch));
        OnPropertyChanged(nameof(ShowRuntimePackageList));
        OnPropertyChanged(nameof(ShowCliToolsList));
        OnPropertyChanged(nameof(ShowPkgMgrList));
        OnPropertyChanged(nameof(ShowUserPathInspector));
        OnPropertyChanged(nameof(ShowEmptyUserPathMessage));
        OnPropertyChanged(nameof(ShowEssentialAppList));
        OnPropertyChanged(nameof(ShowInstalledUpdatesView));
        OnPropertyChanged(nameof(ShowPackageSearchView));
        OnPropertyChanged(nameof(ShowEmptyInstalledMessage));
        OnPropertyChanged(nameof(ShowSearchEmptyPrompt));
        OnPropertyChanged(nameof(ShowSearchNoResults));
        OnPropertyChanged(nameof(SearchBoxWatermark));
        OnPropertyChanged(nameof(ShowEssentialsRestartAdmin));
        OnPropertyChanged(nameof(ActiveViewTitle));
        OnPropertyChanged(nameof(ActiveViewSubtitle));
        OnPropertyChanged(nameof(CanRestorePreviousPath));
        NotifyInspectorVisibility();
    }

    private void OpenValidatedUrl(string? rawUrl)
    {
        if (!ShellLaunchValidator.TryValidateHttpUrl(rawUrl, out var validUri) || validUri is null)
        {
            AppendLog("ERROR",
                $"Blocked invalid URL scheme: {rawUrl}",
                $"Skema URL ditolak demi keamanan: {rawUrl}");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(validUri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", $"Failed to open {validUri.AbsoluteUri}: {ex.Message}", $"Gagal membuka {validUri.AbsoluteUri}: {ex.Message}");
        }
    }

    private void OpenExistingPath(string? rawPath)
    {
        if (!ShellLaunchValidator.TryValidateExistingPath(rawPath, out var fullPath))
        {
            AppendLog("ERROR",
                $"Blocked invalid or missing local path: {rawPath}",
                $"Path lokal tidak valid atau tidak ditemukan: {rawPath}");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendLog("ERROR", $"Failed to open {fullPath}: {ex.Message}", $"Gagal membuka {fullPath}: {ex.Message}");
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        var bgCts = Interlocked.Exchange(ref _bgSchedulerCts, null);
        try { bgCts?.Cancel(); } catch { }
        try { bgCts?.Dispose(); } catch { }

        // Only signal cancellation on the active task; its owner (ProcessQueueLoopAsync or EndTask) disposes it.
        var activeCts = Volatile.Read(ref _activeTaskCts);
        try { activeCts?.Cancel(); } catch { }

        var searchCts = Interlocked.Exchange(ref _searchCts, null);
        try { searchCts?.Cancel(); } catch { }
        try { searchCts?.Dispose(); } catch { }

        CancelPendingInspectorDetails();

        lock (_queueLock)
        {
            while (_pendingQueue.Count > 0)
            {
                var work = _pendingQueue.Dequeue();
                try { work.Cts.Cancel(); } catch { }
                try { work.Cts.Dispose(); } catch { }
            }
            _activeQueueKeys.Clear();
        }

        // Only dispose _taskGate when idle so an in-flight worker releasing the semaphore cannot hit ObjectDisposedException.
        try
        {
            if (_taskGate.Wait(0))
            {
                _taskGate.Dispose();
            }
        }
        catch { }
    }
}
