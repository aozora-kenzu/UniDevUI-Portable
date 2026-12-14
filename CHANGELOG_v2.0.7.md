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
