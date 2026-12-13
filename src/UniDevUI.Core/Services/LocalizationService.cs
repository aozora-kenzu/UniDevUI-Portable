using CommunityToolkit.Mvvm.ComponentModel;

namespace UniDevUI.Core.Services;

public sealed class LocalizationService : ObservableObject
{
    private string _language = "en";

    public string Language
    {
        get => _language;
        set => SetLanguage(value);
    }

    public bool IsIndonesian => _language == "id";
    public bool IsEnglish => _language == "en";

    public void SetLanguage(string lang)
    {
        var norm = string.Equals(lang?.Trim(), "id", StringComparison.OrdinalIgnoreCase) ? "id" : "en";
        if (_language == norm)
        {
            return;
        }
        _language = norm;
        OnPropertyChanged(string.Empty);
    }

    private string Pick(string en, string id) => IsIndonesian ? id : en;

    public string AppTitle => "UniDevUI v2";
    public string TabRuntimes => Pick("Portable Runtimes", "Portable Runtimes");
    public string TabWindowsApps => Pick("Windows Apps", "Windows Apps");
    public string BtnPackages => "packages.conf";
    public string BtnEssentials => "essentials.conf";
    public string BtnReload => Pick("Reload", "Muat Ulang");
    public string BtnOpenFolder => Pick("Open Folder", "Buka Folder");
    public string BtnCheckUpdate => Pick("Check Update", "Cek Update");
    public string BtnCheckLts => BtnCheckUpdate;
    public string BtnSyncDefaults => Pick("Sync Defaults", "Sinkron Bawaan");
    public string BtnChangeFolder => Pick("Change", "Ubah");
    public string TipChangeOutputFolder => Pick("Change Output Path folder", "Ubah folder Output Path");
    public string BtnAbout => Pick("About", "Tentang");

    public string SearchRuntimesPlaceholder => Pick("Filter runtimes or tools...", "Cari runtime atau tool...");
    public string SearchAppsPlaceholder => Pick("Filter Windows apps...", "Cari aplikasi Windows...");

    public string NavWorkspace => Pick("WORKSPACE", "RUANG KERJA");
    public string NavAllPackages => Pick("All Packages", "Semua Paket");
    public string NavCoreRuntimes => Pick("Core Runtimes", "Runtime Inti");
    public string NavDevStack => Pick("Dev Stack", "Dev Stack");
    public string NavCliSdkTools => Pick("CLI & SDK Tools", "Tool CLI & SDK");
    public string NavPackageManagers => Pick("Package Managers", "Package Manager");
    public string NavUserPath => Pick("User PATH", "User PATH");

    public string NavAllEssentials => Pick("All Essentials", "Semua Aplikasi");
    public string NavBrowsers => "Browsers";
    public string NavUtilities => Pick("Archives & Utilities", "Arsip & Utilitas");
    public string NavEditors => Pick("Editors & Shells", "Editor & Shell");
    public string NavOffice => Pick("Media & Office", "Media & Office");
    public string NavChat => Pick("Chat, Mail & Cloud", "Chat, Email & Cloud");
    public string NavDownloaders => Pick("Download Managers", "Download Manager");
    public string NavInstalledUpdates => Pick("Installed & Updates", "Terpasang & Update");
    public string NavPackageSearch => Pick("Package Search", "Cari Paket");

    public string EnvSectionTitle => Pick("ENVIRONMENT", "LINGKUNGAN");
    public string EnvOutputLabel => Pick("Output", "Output");
    public string EnvPathScopeLabel => Pick("PATH Scope", "Cakupan PATH");
    public string EnvPathScopeValue => "HKCU User PATH";
    public string EnvVersionLabel => Pick("Version", "Versi");
    public string EnvFrameworkLabel => Pick("UI Engine", "Mesin UI");
    public string EnvFrameworkValue => "Avalonia 11 (Native)";

    public string RuntimeHeaderTitle => Pick("Core Runtimes & Portable Apps", "Runtime Inti & Aplikasi Portabel");
    public string RuntimeHeaderSubtitle => Pick("Portable extraction without WebView2 overhead", "Ekstraksi portabel tanpa dependensi WebView2");
    public string CliToolsHeaderTitle => Pick("CLI & System SDK Tools", "Tool CLI & SDK Sistem");
    public string CliToolsHeaderSubtitle => Pick("Developer CLIs, Build Tools & System SDKs", "CLI Developer, Build Tools & SDK Sistem");
    public string PkgMgrHeaderTitle => Pick("Package Managers", "Package Manager");
    public string PkgMgrHeaderSubtitle => Pick("Ecosystem CLI package managers (Scoop, Choco, npm, pnpm, Bun, uv, pip, Cargo, .NET, PSGallery)", "Package manager ekosistem CLI");
    public string PathInspectorTitle => Pick("User PATH Inspector", "Inspektur User PATH");
    public string PathInspectorSubtitle => Pick("Manage HKCU\\Environment\\Path evaluation order", "Kelola urutan evaluasi HKCU\\Environment\\Path");

    public string EssentialsHeaderTitle => Pick("Curated Windows Apps", "Aplikasi Windows Pilihan");
    public string EssentialsHeaderSubtitle => Pick("Silent Winget catalog with Registry + ConPTY progress", "Katalog silent Winget dengan deteksi Registry + ConPTY");

    public string BtnIgnoredConf => "ignored_updates.conf";
    public string BtnRestartAdmin => Pick("Restart as Admin", "Jalankan sbg Admin");
    public string BtnInstallWinget => Pick("Install Winget", "Pasang Winget");
    public string BtnRefreshCatalog => Pick("Refresh Catalog", "Segarkan Katalog");
    public string WingetReady => Pick("Winget Ready", "Winget Siap");
    public string WingetMissing => Pick("Winget Not Installed", "Winget Belum Terpasang");
    public string AdminElevated => Pick("Admin (UAC)", "Admin (UAC)");
    public string AdminStandard => Pick("Standard User", "Pengguna Standar");

    public string BtnInstallSelected => Pick("Install Selected", "Pasang Terpilih");
    public string BtnClearSelection => Pick("Clear", "Bersihkan");
    public string BtnUninstall => Pick("Uninstall", "Copot");
    public string BtnDetails => Pick("Details", "Detail");

    public string InstalledHeaderTitle => Pick("Installed Apps & Updates", "Aplikasi Terpasang & Update");
    public string InstalledHeaderSubtitle => Pick("Unified Winget + Scoop, Chocolatey, npm, pnpm, Bun, uv, pip, Cargo, .NET & PSGallery", "Gabungan Winget + Scoop, Chocolatey, npm, pnpm, Bun, uv, pip, Cargo, .NET & PSGallery");
    public string InstalledAppsHeaderTitle => Pick("Installed Applications", "Aplikasi Terpasang");
    public string InstalledAppsHeaderSubtitle => Pick("Separated into user-installed software and Windows built-in apps", "Dipisahkan antara aplikasi yang dipasang pengguna dan aplikasi bawaan Windows");
    public string TabUpdatesOnly => Pick("Updates", "Pembaruan");
    public string TabAllInstalled => Pick("All Installed", "Semua Terpasang");
    public string TabUserApps => Pick("User Apps", "Aplikasi Pengguna");
    public string TabWindowsBuiltIn => Pick("Windows Built-in", "Bawaan Windows");
    public string TabIgnoredPinned => Pick("Ignored", "Diabaikan");
    public string BadgeUserApp => Pick("User App", "Aplikasi Pengguna");
    public string BadgeWindowsBuiltIn => Pick("Windows Built-in", "Bawaan Windows");
    public string SearchInstalledPlaceholder => Pick("Filter installed apps...", "Cari aplikasi terpasang...");
    public string BtnUpdateAll => Pick("Update All", "Perbarui Semua");
    public string BtnSkipVersion => Pick("Skip v", "Lewati v");
    public string BtnPause7d => Pick("Pause 7d", "Jeda 7h");
    public string BtnIgnore => Pick("Ignore", "Abaikan");
    public string BtnRestore => Pick("Restore", "Pulihkan");
    public string BtnUpdateSelected => Pick("Update Selected", "Update Terpilih");
    public string BtnSelectAllUpdates => Pick("Select All", "Pilih Semua");

    public string SearchHeaderTitle => Pick("Unified Package Search", "Pencarian Paket Terpadu");
    public string SearchHeaderSubtitle => Pick("Parallel live search across Winget and active CLI package managers", "Pencarian paralel di Winget dan package manager CLI yang aktif");
    public string SearchUnifiedPlaceholder => Pick("Search any Windows app or CLI package (e.g. obsidian, ripgrep, typescript)...", "Cari aplikasi Windows atau paket CLI (misal: obsidian, ripgrep, typescript)...");
    public string BtnSearch => Pick("Search", "Cari");
    public string BtnPinToEssentials => Pick("Pin to Essentials", "Sematkan ke Pilihan");

    public string BadgePinned => Pick("Curated", "Pilihan");
    public string BadgeIgnored => Pick("Ignored", "Diabaikan");
    public string BadgePaused => Pick("Paused", "Dijeda");
    public string BadgeSkipped => Pick("Skipped", "Dilewati");
    public string BadgeWingetPinned => "Winget Pin";
    public string BadgeDetected => Pick("Detected", "Terdeteksi");

    public string DetailsTitle => Pick("Package Details", "Detail Paket");
    public string DetailsPublisher => Pick("Publisher", "Penerbit");
    public string DetailsLicense => Pick("License", "Lisensi");
    public string DetailsInstaller => Pick("Installer", "Installer");
    public string DetailsHomepage => Pick("Homepage", "Situs Web");
    public string DetailsOpenHomepage => Pick("Open Homepage", "Buka Situs");
    public string DetailsTags => Pick("Tags", "Tag");
    public string DetailsLoading => Pick("Loading metadata...", "Memuat metadata...");

    public string EmptyInstalledList => Pick("No matching packages in this view.", "Tidak ada paket yang cocok di tampilan ini.");
    public string EmptySearchPrompt => Pick("Enter a keyword and press Enter or Search to query Winget and active package managers.", "Masukkan kata kunci lalu tekan Enter atau Cari untuk mencari di Winget dan package manager aktif.");
    public string EmptySearchNoResults => Pick("No matching packages found across active sources.", "Tidak ditemukan paket yang cocok di sumber aktif.");

    public string TerminalTitle => "TERMINAL OUTPUT";
    public string ClearLogTooltip => Pick("Clear terminal logs", "Bersihkan log terminal");
    public string ToggleTerminalTooltip => Pick("Collapse / Expand terminal", "Lipat / Bentangkan terminal");

    public string BtnCancel => Pick("Cancel", "Batal");
    public string StageDownloading => Pick("Downloading", "Mengunduh");
    public string StageExtracting => Pick("Extracting", "Mengekstrak");
    public string StageInstalling => Pick("Installing", "Memasang");

    public string BadgeNotInstalled => Pick("Not Installed", "Belum Terpasang");
    public string BadgeExtractedOnly => Pick("Extracted Only", "Terekstrak Saja");
    public string BadgeActiveInPath => Pick("Active", "Aktif");
    public string BadgeUpToDate => Pick("Up to date", "Terbaru");
    public string BadgeOutdated => Pick("Update available", "Update tersedia");
    public string BadgeAhead => Pick("Ahead", "Lebih baru");
    public string BadgeUnknown => Pick("Installed", "Terpasang");
    public string BadgeCli => "CLI";
    public string BadgeSdk => "SDK";
    public string BadgePkgMgr => "PkgMgr";

    public string BtnDownload => Pick("Download", "Unduh");
    public string BtnReDownload => Pick("Re-download", "Unduh Ulang");
    public string BtnAddToPath => Pick("Add to PATH", "Tambah ke PATH");
    public string BtnSwitchPath => Pick("Switch PATH", "Ganti PATH");
    public string BtnActiveInPath => Pick("Active in PATH", "Aktif di PATH");
    public string BtnRemovePath => Pick("Remove PATH", "Hapus PATH");
    public string BtnDelete => Pick("Delete", "Hapus");

    public string BtnInstall => Pick("Install", "Pasang");
    public string BtnUpdate => Pick("Update", "Perbarui");
    public string BtnFix => Pick("Fix", "Perbaiki");
    public string BtnRefresh => Pick("Refresh", "Segarkan");

    public string PathBtnAddFolder => Pick("+ Add Folder", "+ Tambah Folder");
    public string PathBtnOpen => Pick("Open", "Buka");
    public string PathBtnRemove => Pick("Remove", "Hapus");
    public string PathBadgeManaged => Pick("Managed", "Dikelola");
    public string PathBadgeMissing => Pick("Missing", "Hilang");
    public string PathBadgeDuplicate => Pick("Duplicate", "Duplikat");
    public string PathInspectorEmpty => Pick("No matching User PATH entries.", "Tidak ada entri User PATH yang cocok.");

    public string LabelLtsProvider => Pick("Provider:", "Sumber:");
    public string LabelVersions => Pick("Versions:", "Versi:");
    public string LabelBinary => Pick("Binary:", "Biner:");
    public string LabelLocation => Pick("Location:", "Lokasi:");
    public string LabelWingetId => "Winget ID:";
    public string LabelUacRequired => "UAC";
    public string LabelWinActive => Pick("Windows Active:", "Aktif di Windows:");
    public string LabelLatest => Pick("Latest:", "Terbaru:");
    public string LabelInstalled => Pick("Installed", "Terpasang");
    public string LabelBuildToolsVersion => Pick("Build Tools Version", "Versi Build Tools");
    public string BuildToolsRecommendedNote => Pick(
        "Installs C++ VCTools workload + recommended components only.",
        "Hanya memasang workload C++ VCTools + komponen rekomendasi.");

    public string RailDashboard => Pick("Home", "Beranda");
    public string RailRuntimes => Pick("Runtimes", "Runtimes");
    public string RailTools => Pick("CLI & Mgr", "CLI & Mgr");
    public string RailWinApps => Pick("Win Apps", "Win Apps");
    public string RailInstalled => Pick("Installed", "Terpasang");
    public string RailUpdates => Pick("Updates", "Update");
    public string RailSearch => Pick("Search", "Cari");
    public string RailPath => Pick("PATH", "PATH");
    public string RailConfigs => Pick("Configs", "Config");

    public string LabelInspector => Pick("INSPECTOR", "INSPEKTOR");
    public string LabelSelectItem => Pick("Select an item from the list to inspect and manage it.", "Pilih item dari daftar untuk inspeksi dan pengelolaan.");
    public string DashboardTitle => Pick("Workspace Overview", "Ringkasan Ruang Kerja");
    public string DashboardSubtitle => Pick("Live runtime, tool, update, and PATH telemetry", "Telemetri runtime, tool, update, dan PATH");
    public string ConfigsTitle => Pick("Configuration & Environment", "Konfigurasi & Lingkungan");
    public string ConfigsSubtitle => Pick("Directories, .conf files, elevation, Winget speed & package managers", "Direktori, file .conf, admin, percepatan Winget & package manager");

    public string AboutTitle => Pick("About UniDevUI v2", "Tentang UniDevUI v2");
    public string AboutSubtitle => Pick(
        "Native .NET 10 + Avalonia UI Edition (Zero Edge / WebView2)",
        "Edisi Native .NET 10 + Avalonia UI (Tanpa Edge / WebView2)");
    public string AboutVersionLabel => Pick("Version", "Versi");
    public string AboutEngineLabel => Pick("UI Engine", "Mesin UI");
    public string AboutConfigDirLabel => Pick("Config Dir", "Folder Konfigurasi");
    public string AboutOutputDirLabel => Pick("Output Folder", "Folder Output");
    public string AboutAppDirLabel => Pick("App Folder", "Folder Aplikasi");
    public string AboutCloseBtn => Pick("Close", "Tutup");

    public string QueueTitle => Pick("OPERATION QUEUE", "ANTRIAN PROSES");
    public string QueueWaiting => Pick("Queued", "Menunggu");
    public string QueueDone => Pick("Done", "Selesai");
    public string QueueFailed => Pick("Failed", "Gagal");
    public string QueueCancelled => Pick("Cancelled", "Dibatalkan");

    public string WingetAccelTitle => Pick("Winget Download Accelerator", "Percepat Download Winget");
    public string WingetAccelEnabled => Pick("Active (WinINet multi-stream downloader)", "Aktif (WinINet downloader cepat)");
    public string WingetAccelDisabled => Pick("Standard (Delivery Optimization)", "Standar (Delivery Optimization)");
    public string BtnEnableAccel => Pick("Enable Accelerator", "Aktifkan Percepatan");
    public string BtnDisableAccel => Pick("Disable Accelerator", "Matikan Percepatan");

    public string CargoPerfTitle => Pick("CARGO / RUST BUILD PERFORMANCE", "PERFORMA BUILD CARGO / RUST");
    public string CargoBinstallTitle => Pick("cargo-binstall (Prebuilt Binaries)", "cargo-binstall (Binary Siap Pakai)");
    public string CargoBinstallInstalled => Pick("Installed — downloads prebuilt binaries when available", "Terpasang — mengunduh binary siap pakai jika tersedia");
    public string CargoBinstallMissing => Pick("Not installed — Cargo compiles crates from source", "Belum terpasang — Cargo meng-compile crate dari source");
    public string BtnInstallBinstall => Pick("Install cargo-binstall", "Pasang cargo-binstall");
    public string BtnUpdateBinstall => Pick("Update", "Perbarui");
    public string CargoPreferBinstallLabel => Pick("Prefer cargo-binstall before compiling from source", "Utamakan cargo-binstall sebelum compile dari source");
    public string CargoLowPriorityLabel => Pick("Run Cargo compilation at BelowNormal CPU priority", "Jalankan kompilasi Cargo di prioritas CPU BelowNormal");
    public string CargoBuildJobsLabel => Pick("Cargo compile thread limit (--jobs)", "Batas thread kompilasi Cargo (--jobs)");

    public string PkgMgrConfigTitle => Pick("Package Managers Activation & Install", "Aktivasi & Instalasi Package Manager");
    public string PkgMgrConfigSubtitle => Pick("Install missing CLI ecosystems or add to User PATH", "Pasang package manager yang belum terinstal atau aktifkan ke User PATH");
    public string CloseToTrayLabel => Pick("Close window to System Tray", "Tutup jendela ke System Tray");
    public string AutoCheckUpdatesLabel => Pick("Auto-check UniDevUI updates on startup", "Cek pembaruan UniDevUI otomatis saat startup");

    public string AppUpdateTitle => Pick("Application Update", "Pembaruan Aplikasi");
    public string BtnCheckAppUpdate => Pick("Check App Update", "Cek Update Aplikasi");
    public string BtnDownloadRestartUpdate => Pick("Download & Restart", "Unduh & Restart");
    public string OpenGitHubBtn => Pick("Open GitHub", "Buka GitHub");
    public string ContactTelegramBtn => Pick("Contact Telegram", "Hubungi Telegram");
    public string TrayShowApp => Pick("Show UniDevUI", "Tampilkan UniDevUI");
    public string TrayCheckLts => Pick("Check Updates", "Cek Update");
    public string TrayRefreshCatalog => Pick("Refresh Catalog", "Muat Ulang Katalog");
    public string TrayQuitApp => Pick("Quit UniDevUI", "Keluar UniDevUI");

    public string FormatTrayUpdatesTooltip(int count) => count > 0
        ? Pick($"UniDevUI v2 — {count} update(s) available", $"UniDevUI v2 — {count} pembaruan tersedia")
        : "UniDevUI v2";

    public string FormatTrayToastTitle(int count) =>
        Pick($"UniDevUI v2 — {count} Update(s) Available", $"UniDevUI v2 — {count} Pembaruan Tersedia");

    public string RailLogs => Pick("Logs", "Log");
    public string LogsTitle => Pick("Activity & Terminal Logs", "Log Aktivitas & Terminal");
    public string LogsSubtitle => Pick("Live stream of all downloads, Winget operations, and package manager output", "Catatan langsung seluruh unduhan, operasi Winget, dan output package manager");
    public string LogsSearchPlaceholder => Pick("Filter logs by keyword or package...", "Filter log berdasarkan kata kunci atau paket...");
    public string BtnCopyLogs => Pick("Copy Logs", "Salin Log");
    public string BtnClearLogs => Pick("Clear Logs", "Bersihkan Log");
    public string AutoCheckDelayLabel => Pick("Background check interval (System Tray)", "Interval cek otomatis (System Tray)");
    public string UacModalTitle => Pick("Administrator Privileges Required (UAC)", "Memerlukan Akses Administrator (UAC)");
    public string BtnRestartNowAdmin => Pick("Restart as Administrator", "Restart sebagai Administrator");
    public string PathBtnRestore => Pick("Restore Previous PATH", "Pulihkan PATH Sebelumnya");
}
