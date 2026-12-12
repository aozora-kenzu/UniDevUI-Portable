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
