<div align="center">

<img src="src/UniDevUI.App/Assets/appicon.png" alt="UniDevUI Logo" width="96" height="96" />

<h1>UniDevUI v2 (v2.0.7)</h1>

<p><strong>Native Portable Windows Developer Runtimes, CLI Ecosystems &amp; App Manager</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 11</strong> &middot; Zero Edge / WebView2 Overhead &middot; Styled with Zed-Inspired Dark Dock UI &amp; Ioskeley Mono</p>

<p>
  <a href="https://github.com/aozora-kenzu/UniDevUI-Portable/actions/workflows/ci.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/UniDevUI-Portable/ci.yml?logo=githubactions&amp;logoColor=white" alt="CI" /></a>
  <a href="https://github.com/aozora-kenzu/UniDevUI-Portable/actions/workflows/release.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/UniDevUI-Portable/release.yml?logo=githubactions&amp;label=release&amp;logoColor=white" alt="Release build" /></a>
  <a href="https://github.com/aozora-kenzu/UniDevUI-Portable/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/UniDevUI-Portable?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/UniDevUI-Portable/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/UniDevUI-Portable?logo=github&amp;logoColor=white" alt="Last commit" /></a>
</p>

<p>
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/UniDevUI-Portable?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/UniDevUI-Portable/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/UniDevUI-Portable/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-11.3-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 11.3" />
</p>

<p>
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://botsec.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
</p>

<br />

<img src="docs/screenshots/runtimes.png" alt="UniDevUI v2 Main Workspace" width="900" />

</div>

---

## Overview

**UniDevUI v2** is a fast, portable Windows desktop utility designed for developers who want clean, reproducible environments without OS registry clutter. Version 2 is rebuilt natively from the ground up on **.NET 10** and **Avalonia UI 11**, delivering an ultra-crisp Zed-inspired Master-Detail workspace with zero embedded browser (no WebView2 overhead).

Install and switch portable language runtimes, bootstrap 10 CLI package managers cleanly under HKCU User `PATH`, browse installed software separated into **User Apps** and **Windows Built-in**, manage curated Windows apps via Winget + ConPTY progress streaming, review cross-ecosystem updates selectively, and run automated background checks directly from the System Tray.

---

## Screenshots

| Workspace Overview (`Home`) | Portable Runtimes & Inspector (`Runtimes`) |
| :---: | :---: |
| <img src="docs/screenshots/dashboard.png" alt="Workspace Overview" /> | <img src="docs/screenshots/runtimes.png" alt="Portable Runtimes & Inspector" /> |
| **CLI Tools & Package Managers (`CLI & Mgr`)** | **Curated Windows Apps (`Win Apps`)** |
| <img src="docs/screenshots/tools.png" alt="CLI Tools & Package Managers" /> | <img src="docs/screenshots/apps.png" alt="Curated Windows Apps" /> |
| **Selective Updates & Policies (`Updates`)** | **User PATH Inspector (`PATH`)** |
| <img src="docs/screenshots/updates.png" alt="Multi-Ecosystem Updates" /> | <img src="docs/screenshots/path.png" alt="User PATH Inspector" /> |
| **Activity & Terminal Logs (`Logs`)** | **Configs, Winget Speed & About (`Configs`)** |
| <img src="docs/screenshots/logs.png" alt="Activity & Terminal Logs" /> | <img src="docs/screenshots/configs.png" alt="Configuration & About" /> |

---

## Highlights

- **Zed Dock Workspace & Ioskeley Mono Typography**
  Left navigation rail (`Home`, `Runtimes`, `CLI & Mgr`, `Win Apps`, `Installed`, `Updates`, `Search`, `PATH`, `Logs`, `Configs`), clean master data tables with ellipsis truncation, docked right-hand Inspector panel, collapsible bottom Terminal Drawer, and persistent window size/maximized state restore.
- **Dedicated `Installed` View (User Apps vs Windows Built-in)**
  Separates installed software into **User Apps**, **Windows Built-in**, and **All Installed**, keeping **Updates** focused purely on available updates and ignored/pinned policies.
- **Sequential Operation Queue with Live Transfer Metrics**
  All runtime downloads, Winget installs, and ecosystem updates run in strict sequential order—never concurrently—displaying app icons, progress bars, live download speeds, cancel controls, optimistic post-update UI refresh, and automatic 2-second dismiss after completion.
- **Portable Runtimes, Per-Page `Check Update` & Safe HKCU User `PATH` Manager**
  Versioned archive extraction (`.zip`, `.tar.gz`, `.tar.xz`, `.7z`) to your chosen output folder (`C:\AppPath` by default), split `Check Update` actions for **Runtimes** (LTS/stable `packages.conf`), **CLI & Mgr**, and **Home** (both in parallel), plus a full User `PATH` inspector with automatic backup/restore.
- **Visual Studio Build Tools 2026 & 2022 Selector**
  Side-by-side detection via `vswhere.exe` with an Inspector version dropdown for **Visual Studio 2026 (v18)** and **Visual Studio 2022 (v17)**, installing only the C++ `VCTools` workload + recommended components (`--add Microsoft.VisualStudio.Workload.VCTools --includeRecommended`).
- **11-Ecosystem Unified Search & Multi-Manager Updates**
  Real-time parallel search across **Winget, Scoop, Chocolatey, npm, pnpm, Bun, uv, pip, Cargo, .NET Tool, and PSGallery (PS7)** ranked by relevance, plus selective row checkboxes (`Update All` / `Update Selected`) and update policies (*Skip Version*, *Pause 7 Days*, *Ignore / Winget Pin*).
- **UAC Administrator Confirmation Guard**
  Automatically detects packages requiring UAC elevation (e.g., Chocolatey, VS Build Tools, elevated Winget installers) *before* downloading and prompts a clean modal dialog to **Restart as Administrator** seamlessly with single-instance handoff.
- **Winget WinINet Accelerator, Unknown-Version Recovery & System Tray Updates**
  One-click toggle for Winget's fast `wininet` downloader in `Configs`, automatic executable version probing & `--include-unknown` retry for apps with empty Registry `DisplayVersion` (e.g., Sublime Text 4), configurable background check interval (`Off`, `15 min` to `24 hours`), dynamic amber tray icon badge + tooltip counter, and Windows desktop toast notifications when hidden in the tray.
- **Cargo / Rust Build Acceleration & CPU Controls**
  One-click `cargo-binstall` setup in `Configs` to download prebuilt Rust CLI binaries (with automatic fallback to `cargo install`), configurable parallel compile thread limit (`--jobs` / `CARGO_BUILD_JOBS`), and `BelowNormal` CPU priority so Windows stays responsive during source builds.
- **100% Portable Multi-Tier App Icon Pipeline**
  Resolves icons in priority order: **Curated Bundled SVGs** → **Windows System Icons** (`DisplayIcon` / `InstallLocation` `.exe` / MSIX `AppxManifest.xml` for installed apps) → **Portable SVG Cache** (`data/icons/`) → **`icons.botsec.dev` (Iconify API + mirrors)** → **`Devolutions/UniGetUI`** → **Google Favicon Grabber** (real non-blocklisted `Homepage` domains, rejecting 16×16 globe placeholders) → **Bundled `fluent-color:apps-48` fallback**, with dark-theme SVG & Figma alpha-mask normalization.
- **Smart Severity Logs & Portable Self-Updater**
  Full-page searchable `Logs` workspace with level filters (`INFO`, `OK`, `WARN`, `ERROR`, `CMD`), intelligent `stderr` severity classification (keeping normal CLI progress like `go: downloading` or Cargo compilation neutral instead of red errors), and fail-closed SHA-256 verified portable self-update & restart targeting [`aozora-kenzu/UniDevUI-Portable`](https://github.com/aozora-kenzu/UniDevUI-Portable).

---

## Supported Ecosystems

| Category | Included Runtimes, Tools & Managers |
| :--- | :--- |
| **Core Runtimes & Stack** | Node.js (LTS), PHP (NTS x64), Composer, Go, Git Portable (MinGit), PocketBase, SQLite Tools, Python (Standalone), .NET SDK (LTS), Rust Toolchain (MSVC), WinLibs GCC (MinGW-w64), CMake, 7-Zip CLI |
| **CLI & SDK Bootstrap** | Wails CLI v2, Wails CLI v3, Tauri CLI (`cargo-tauri`), Visual Studio Build Tools **2026 (v18) & 2022 (v17)** (`VCTools` + Recommended), Microsoft Edge WebView2 Runtime |
| **Package Managers** | Scoop, Chocolatey, npm, pnpm, Bun, uv (Astral), pip, Cargo, .NET Global Tool, PSGallery (PowerShell 7) |
| **Windows Apps Catalog** | 27+ curated essentials configured in `data/essentials.conf` (Winget & MS Store sources) plus live multi-manager package discovery |

---

## Portable Setup & Directory Layout

Download either the standalone `UniDevUI.exe` or the portable `UniDevUI-v2.0.7-win-x64-portable.zip` archive from the [Releases](https://github.com/aozora-kenzu/UniDevUI-Portable/releases) page (verified via `UniDevUI.exe.sha256` / `UniDevUI-v2.0.7-win-x64-portable.zip.sha256`) and place `UniDevUI.exe` in any writable folder (e.g., `D:\Tools\UniDevUI\`).

On first launch, configs and icon caches are stored inside the portable `data/` directory alongside `UniDevUI.exe` (with automatic migration from legacy root `.conf` files):

```text
UniDevUI/
├── UniDevUI.exe
└── data/
    ├── packages.conf            # Portable runtime versions & download URLs
    ├── essentials.conf          # Curated Windows apps catalog (Winget / MS Store)
    ├── ignored_updates.conf     # Skipped versions, 7-day pauses & Winget pins
    ├── icon_database_v2.json    # Cached Devolutions/UniGetUI icon & screenshot index
    ├── icons/                   # Portable cached SVGs downloaded from icons.botsec.dev
    └── icon_cache/              # Decoded remote PNG/ICO/SVG thumbnail cache
```

User-specific machine preferences and recovery backups are stored under `%APPDATA%\UniDevUI\`:
- `settings.json` — UI language (`en`/`id`), output path, close-to-tray behavior, background check interval, Cargo build performance (`cargoBuildJobs`, `cargoPreferBinstall`, `cargoLowPriority`), window geometry
- `size_cache.json` — cached package download sizes
- `path_backup.json` — automatic HKCU User `PATH` backup for one-click restore

---

## Build, Test & Publish from Source

### Prerequisites
- [Windows 10 / 11 (x64)](https://www.microsoft.com/windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Quick Build & Test (`build.bat`)
Runs Release unit tests and publishes a self-contained single-file executable to `dist\win-x64\UniDevUI.exe` (with `.sha256` checksum):
```bat
build.bat
```
Optional flags:
- `build.bat --no-pause` — skip interactive `pause` at the end (recommended for CI / scripted runs)
- `build.bat --fd` — framework-dependent single-file build (smaller binary; requires .NET 10 Desktop Runtime)
- `build.bat --no-test` — skip running unit tests before publishing

### Manual Commands
```powershell
dotnet test --configuration Release
dotnet build src\UniDevUI.App\UniDevUI.App.csproj -c Release
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1 -SelfContained
```

---

## Solution Architecture

```text
UniDevUI_v2/
├── build.bat                  # One-click Release test + portable single-file build wrapper
├── src/
│   ├── UniDevUI.Core/         # Pure .NET 10 services: Archives, Winget/ConPTY, 11 PkgMgrs, System Icons, PATH, Configs, Updater, Notifications
│   └── UniDevUI.App/          # Avalonia UI 11 MVVM desktop app, Zed theme resources, bundled Ioskeley Mono & SVG icons, TrayIcon
├── tests/
│   └── UniDevUI.Core.Tests/   # Offline xUnit verification suite (76 tests: parsers, Cargo options, Winget unknown-version, 7z/ZIP security, icons, updater, PATH)
└── scripts/
    └── publish.ps1            # Single-file win-x64 release publisher + SHA-256 generator
```

---

## Support & Links

- **Developer:** Aozora Kenzu
- **Organization:** AKZ Team
- **Email:** [aozora@botsec.dev](mailto:aozora@botsec.dev)
- **Website:** [https://botsec.dev](https://botsec.dev)
- **Telegram:** [@AozoraKZ](https://t.me/AozoraKZ)
- **Repository:** [aozora-kenzu/UniDevUI-Portable](https://github.com/aozora-kenzu/UniDevUI-Portable)

---

## License

This project is licensed under the **MIT License** — see the [LICENSE](LICENSE) file for full details.
