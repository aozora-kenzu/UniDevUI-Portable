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
