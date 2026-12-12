## [2.0.5] - 2026-12-13

Faster Winget ConPTY Downloads & Clean Release Assets

### Fixed

- Fixed slow Winget app downloads and updates inside UniDevUI compared to Windows Terminal by eliminating O(N²) ConPTY buffer stalls on VT-only progress frames (without CR/LF), increasing ConPTY pipe/read buffers (64 KB pipe, 16 KB read), removing invalid `STARTF_USESTDHANDLES` on ConPTY startup, auto-replying to VT cursor position queries (`\x1b[6n`), and throttling ConPTY UI progress updates to 150 ms (`ConPtyRunner.cs`).
- Added `--disable-interactivity` to Winget install/upgrade/uninstall commands (`WingetService.cs`) and cancelled in-flight Inspector `winget show` queries when starting a Winget package action (`MainWindowViewModel.cs`) to avoid local Winget index contention.
- Removed `CHANGELOG_<tag>.md` from GitHub Release downloadable Assets in `.github/workflows/release.yml` so Assets only contain executable, ZIP, and SHA-256 artifacts while changelog notes remain rendered cleanly in the Release description body.
