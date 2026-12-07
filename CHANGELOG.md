# Changelog

All notable changes to UniDevUI-Portable are documented here.
The format is based on Keep a Changelog.

## [Unreleased]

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
