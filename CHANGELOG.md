# Changelog

All notable changes to UniDevUI-Portable are documented here.
The format is based on Keep a Changelog.

## [Unreleased]

## [2.0.7] - 2026-12-14

Security Hardening, Store Version Cleanup & Regression Tests

### Security

- Removed untrusted `PATH` fallback from `ArchiveService.FindSevenZipBinary` so 7-Zip fallback extraction only uses verified local runtime or `Program Files` installations and logs the resolved binary path.
- Restricted portable ZIP self-updates (`AppUpdaterService.SelectUpdateExeEntry`) to accept only a single root-level `UniDevUI.exe` entry, rejecting archives with missing, duplicate, or nested `.exe` binaries.
- Hardened `7z l -slt` pre-scan parsing (`ArchiveService.ValidateSevenZipListingOutput`) to parse structured entry blocks strictly after the `----------` header separator so entries matching the archive filename cannot bypass traversal, symlink, or size validation.

### Fixed

- Fixed Microsoft Store (`msstore`) and unknown-version Winget packages displaying `vUnknown` in **Package Search** (`SearchResultItemViewModel`), **Inspector** (`DetailsVersionDisplay` / `WingetService.ParseWingetShowOutput`), and **Installed** views by cleaning `"Unknown"` versions and rendering `Store` / `latest` badges instead.
- Added non-silent `WARN` logging to diagnostic status probes (`RefreshWingetAcceleratorStatus`, `RefreshCargoBinstallStatus`) in `MainWindowViewModel`.

### Changed

- Added injectable `replaceAction` hook to `AtomicFileService.WriteAllTextAtomic` and expanded the offline unit test suite to 76 tests covering untrusted `PATH` 7-Zip rejection, structured `7z l -slt` pre-scan, strict ZIP update selection, `AtomicFileService` replace fallback/cleanup, `msstore` unknown-version sanitization, and ConPTY short timeout termination.

## [2.0.6] - 2026-12-14

Cargo Build Acceleration & Winget Unknown-Version Fix

### Added

- Added automatic `cargo-binstall` prebuilt binary support with graceful fallback to `cargo install` across Cargo package operations (`PackageManagerHubService`) and Tauri CLI installation/updates (`ToolsService`), plus a one-click **Install cargo-binstall** action in **Configs**.
- Added Cargo build performance settings in **Configs** (`AppSettings` / `SettingsService`): configurable compile thread limit (`--jobs` and `CARGO_BUILD_JOBS`), preference toggle for `cargo-binstall`, and `BelowNormal` CPU priority for Cargo compilation processes so Windows remains responsive during heavy Rust builds.
- Added `--no-pause` flag support to root `build.bat` for non-interactive CI and scripted local builds.

### Changed

- Aligned `.github/workflows/release.yml` with the portable release standard (`UniDevUI - vX.Y.Z` release name and 4 release assets: `UniDevUI.exe`, `UniDevUI.exe.sha256`, `UniDevUI-vX.Y.Z-win-x64-portable.zip`, and `UniDevUI-vX.Y.Z-win-x64-portable.zip.sha256`).
- Added `PLAN.md`, `REVIEW.md`, `.env`, and `*.db` ignores to `.gitignore` and explicit `Authors` / `AssemblyVersion` / `FileVersion` metadata in `UniDevUI.App.csproj`.

### Fixed

- Fixed Winget packages with an empty Windows Registry `DisplayVersion` (such as **Sublime Text 4**, `SublimeHQ.SublimeText.4`) displaying `vUnknown` and showing false updates by probing the primary executable's `FileVersionInfo` (`WingetService.EnrichUnknownVersionsFromRegistry`) and suppressing up-to-date phantom updates.
- Fixed Winget upgrades failing with exit code `0x8A15002B` (`-1978335189`) on unknown-version packages by automatically retrying `winget upgrade` with `--include-unknown` when Winget reports an undetermined version (`WingetService.RunEssentialActionAsync`).
- Fixed `InstalledAppItemViewModel` and `SearchResultItemViewModel` version formatting so empty or unknown installed versions never render as `vUnknown` or `v → v...`.

## [2.0.5] - 2026-12-13

Faster Winget ConPTY Downloads & Clean Release Assets

### Fixed

- Fixed slow Winget app downloads and updates inside UniDevUI compared to Windows Terminal by eliminating O(N²) ConPTY buffer stalls on VT-only progress frames (without CR/LF), increasing ConPTY pipe/read buffers (64 KB pipe, 16 KB read), removing invalid `STARTF_USESTDHANDLES` on ConPTY startup, auto-replying to VT cursor position queries (`\x1b[6n`), and throttling ConPTY UI progress updates to 150 ms (`ConPtyRunner.cs`).
- Added `--disable-interactivity` to Winget install/upgrade/uninstall commands (`WingetService.cs`) and cancelled in-flight Inspector `winget show` queries when starting a Winget package action (`MainWindowViewModel.cs`) to avoid local Winget index contention.
- Removed `CHANGELOG_<tag>.md` from GitHub Release downloadable Assets in `.github/workflows/release.yml` so Assets only contain executable, ZIP, and SHA-256 artifacts while changelog notes remain rendered cleanly in the Release description body.

## [2.0.4] - 2026-12-13

Updater Rollback, Offline Resilience & Runtime Reliability

### Fixed

- Fixed portable self-updater retry rollback in `AppUpdaterService` by preserving the staged `.new` binary via `Copy-Item` across retry attempts, enforcing `-LiteralPath` on all `Test-Path` checks (for paths containing `[` or `]`), and verifying `Process.Start` succeeds before marking the updater as launched.
- Fixed Windows batch wrapper invocation (`cmd.exe /d /s /c`) in `ToolsService` and `PackageManagerHubService` so `.cmd`/`.bat` executables and arguments containing spaces are quoted safely without `cmd.exe` stripping outer quotes.
- Fixed offline icon lookup storms in `AppIconCacheService` by adding a 60-second network circuit breaker after consecutive full-mirror failures, upgrading in-memory icon cache eviction to tiered LRU (protecting bundled `asset:*` icons), and cleaning up `.tmp.<guid>` staging files on move failures in `AppIconCacheService` and `IconDatabaseService`.
- Fixed transactional runtime folder replacement in `ArchiveService.InstallPackageAsync` to use an atomic same-volume `Directory.Move` inside the rollback `try/catch` block so locked binaries fail cleanly without splitting an existing installation.
- Fixed `ToolsService.ClassifyStderrLogLevel` false negatives by evaluating error and warning markers before falling back to neutral `STDOUT`, ensuring lines like `Installing ... failed: access is denied` are classified as `ERROR`.
- Fixed `Clean Issues (N)` button mismatch in `MainWindowViewModel` by counting only cleanable User `PATH` entries (duplicates and malformed paths) separately from missing folders, keeping `PathHealthSummary` accurate.
- Fixed stale `UpdateSelectedCount` after optimistic package uninstall/update, guarded `EnqueueOperation` / `EnqueueUi` against post-`Dispose()` worker launches, removed redundant `OnLanguageChanged` firing on WinINet toggle, cached the badged System Tray `WindowIcon` in `App.axaml.cs`, and pre-computed cleaned Registry display names in `SystemIconCatalog`.

## [2.0.3] - 2026-12-11

Stability, Resource Safety & Build Automation

### Added

- Added root `build.bat` wrapper script to run Release unit tests and publish the portable single-file executable via `scripts/publish.ps1` (supports `--self-contained`, `--fd` / `--framework-dependent`, and `--no-test`).
- Added a dedicated **Installed** navigation section in the activity rail that separates installed software into **User Apps**, **Windows Built-in**, and **All Installed**, keeping **Updates** focused on available updates and ignored entries.
- Added a **Visual Studio Build Tools** version selector dropdown in the Inspector supporting **2026 (v18)** (`Microsoft.VisualStudio.BuildTools`) and **2022 (v17)** (`Microsoft.VisualStudio.2022.BuildTools`) side-by-side detection, installing only the `VCTools` workload + recommended components (`--add Microsoft.VisualStudio.Workload.VCTools --includeRecommended`).
- Added portable `.zip` archive (`UniDevUI-<tag>-win-x64.zip`), unified `SHA256SUMS.txt`, tag-vs-`.csproj` version verification, and `--self-test` smoke check to `.github/workflows/release.yml`.
- Added `HttpClientFactory` backed by `SocketsHttpHandler` (`PooledConnectionLifetime = 10 min`) across all long-lived service HTTP clients to prevent stale DNS in tray-resident sessions.

### Changed

- Resolved `MainWindowViewModel.AppVersion` dynamically from assembly informational version metadata so `<Version>` in `UniDevUI.App.csproj` is the single source of truth.
- Renamed **Check LTS** to **Check Update** and split update checks by page: **Runtimes** checks portable runtime LTS/stable releases (`packages.conf`), **CLI & Mgr** checks CLI/SDK/package manager versions, and **Home** / System Tray check both in parallel.
- Optimized terminal log streaming to update `FilteredLogs` incrementally in O(1) and coalesced terminal auto-scroll without forcing `UpdateLayout()` per line.
- Parallelized `winget list` alongside the 10-manager catalog scan (with concurrency raised from 3 to 6 in `PackageManagerHubService`) for significantly faster catalog refreshes.
- Updated icon resolution order to prioritize curated bundled SVGs (`Assets/Icons/*.svg`), Windows system icons for installed apps (`DisplayIcon` / `InstallLocation` / MSIX `AppxManifest.xml`), portable SVG caches (`<appDir>\data\icons\`), `icons.botsec.dev` (primary online + Iconify mirrors), `Devolutions/UniGetUI` (fallback with portable `<appDir>\data\icon_database_v2.json` cache), Google Favicon Grabber (real non-blocklisted `Homepage` domains only, rejecting 16×16 globe placeholders), and bundled `fluent-color:apps-48` default fallback.
- Added `.gitattributes` to enforce consistent LF/CRLF line endings across C#, XAML, scripts, and Windows batch files.
- Updated `.gitignore` to ignore root-level `*.zip` build artifacts.

### Fixed

- Fixed Scoop search parsers (`ParseScoopSearch` and `ParseScoopSearchFast`) emitting fake `WARN` / `vNo` entries when `scoop-search` outputs `WARN No matches found.`.
- Fixed CLI progress output written to `stderr` (such as `go: downloading ...`, Cargo compilation, Git cloning, and `npm notice`) displaying as red `[STDERR]` error rows; `stderr` lines are now classified into neutral `[STDOUT]`, amber `[WARN]`, or red `[ERROR]` based on actual severity.
- Fixed package icon ID normalization for Windows Registry (`ARP\`), `MSIX\`, `{GUID}`, and Microsoft Store (`9...`) IDs so publisher tokens (`mozilla`, `microsoft`) no longer hijack product icons such as Firefox and Thunderbird, and prevented `winget show` error noise in the Inspector for unmanaged `ARP\`/`MSIX\` entries.
- Fixed update selection checkboxes appearing in the **Installed** view without update action buttons, tightened `"paint"` matching in `IsWindowsBuiltInApp` to prevent false positives on third-party apps, and aligned CamelCase icon cache slugs.
- Fixed updated or uninstalled packages remaining visible in the **Updates** tab until the entire queue and full catalog scan finished by applying immediate optimistic UI state updates across all package managers.
- Fixed potential Win32 handle double-close in `ConPtyRunner` by transferring `outRead` ownership atomically via `Interlocked.Exchange`.
- Fixed temporary update directory and staged `.new` binary cleanup on error paths in `AppUpdaterService`, and switched disk cache writes to unique `.tmp.<guid>` staging files.
- Fixed native `SKSvg` disposal, shared in-flight cancellation propagation, transient negative caching, unbounded memory cache growth, and unnecessary local `D:\thesvg` disk probes in `AppIconCacheService`.
- Implemented `IDisposable` on `MainWindowViewModel` (with race-safe queue/semaphore shutdown handling) and detached `MainWindow` event handlers to cleanly release background schedulers, cancellation tokens, and semaphores on application exit.

## [2.0.2] - 2026-12-07

Security Hardening, Atomic Storage & Reliability

### Security

- Enforced fail-closed SHA-256 checksum, byte-size, PE executable, and optional Authenticode verification for portable self-updates and package downloads, and removed unverified external `7zr.exe` auto-downloads.
- Added Zip-Slip pre-scan (`7z l -slt`), TAR symlink/hardlink target boundary validation, and archive bomb limits (entry count, single-file size, total size, and compression ratio) across ZIP, TAR, and 7z extraction.
- Replaced generic shell execution with strict `http`/`https` URI and existing-path validators (`ShellLaunchValidator`), and unified package ID allowlists (`IsSafePackageId`) and `ArgumentList`-based batch invocation across all package managers.

### Added

- Added HKCU User `PATH` registry backups (`%APPDATA%\UniDevUI\path_backup.json`), length bounds checks, optimistic concurrency guards, and a **Restore Previous PATH** action in the PATH Inspector.
- Added GitHub Actions CI (`ci.yml`) and CHANGELOG-driven portable Release (`release.yml`) workflows, plus automatic `.sha256` checksum output and clean output staging in `scripts/publish.ps1`.
- Added `--self-test` startup health verification and rollback recovery to `<exe>.bak` (with `data/update_error.log`) during portable self-updates.
- Expanded unit test coverage (57 offline tests) covering integrity verification, archive limits, rollback recovery, strict config parsing, package ID validation, PATH backups, and localized Winget table parsing.

### Changed

- Subset embedded `Ioskeley Mono` TTF fonts to Latin + UI glyphs (reducing font payload from ~8.5 MB to ~1.34 MB), removed unused `Avalonia.Fonts.Inter`, and extended global font styles across all Avalonia controls.
- Hardened config and cache persistence (`SettingsService`, `WingetSettingsService`, `PackagesConfigService`, `EssentialsConfigService`, `IgnoredConfigService`, `SizeProbeService`, `PathManagerService`) with atomic writes and `.corrupt-<timestamp>` preservation.
- Updated `InstallPackageAsync` to use transactional `<target>.old-*` backup/rollback and `CleanUserPathEntries` to preserve temporarily offline or unexpanded directories.

### Fixed

- Fixed ViewModel concurrency races, missing null/empty guards, silent exception swallowing, and per-item `_taskGate` queueing in `MainWindowViewModel`.
- Fixed `ConPtyRunner` reader hangs with process-tree termination and a 30-minute watchdog timeout, strict `version ` parsing in `packages.conf`, exact-match NuGet v2 detail lookup, and locale-agnostic positional column parsing in `WingetService`.
- Fixed Winget detail cache TTL/eviction, Node/PHP LTS metadata edge cases, GitHub API rate-limit diagnostics, PSGallery `-ErrorAction Stop`, Scoop fast-path fallback, and `AutoCheckIntervalMinutes` normalization.

## [2.0.1] - 2026-12-07

Localized System Tray & Stability Polish

### Added

- Native .NET 10 + Avalonia UI 11 portable Windows release (`v2.0.0`) featuring a Zed-inspired dark dock workspace, bundled Ioskeley Mono typography, and zero WebView2 dependency.
- Unified 11-ecosystem package manager hub, Winget ConPTY progress streaming, portable HKCU User PATH inspector, sequential operation queue, dedicated Logs workspace, system tray integration, and portable self-updater.
- Application screenshots covering all major workspace views in `README.md`.
- Unit tests validating English and Indonesian localization for system tray menu labels and update tooltips.

### Fixed

- System tray menu items, tooltips, and desktop update notifications now follow the active application language (English / Indonesian) and refresh dynamically on language switch.
- Updated application version metadata in `UniDevUI.App.csproj` and `MainWindowViewModel` to `2.0.1`.
