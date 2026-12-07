<div align="center">

<img src="src/UniDevUI.App/Assets/appicon.png" alt="UniDevUI Logo" width="96" height="96" />

<h1>UniDevUI v2 (v2.0.2)</h1>

<p><strong>Native Portable Windows Developer Runtimes, CLI Ecosystems &amp; App Manager</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 11</strong> &middot; Zero Edge / WebView2 Overhead &middot; Styled with Zed-Inspired Dark Dock UI &amp; Ioskeley Mono</p>

<p>
  <a href="https://github.com/aozora-kenzu/UniDevUI-Portable/releases">
    <img src="https://img.shields.io/github/v/release/aozora-kenzu/UniDevUI-Portable?style=for-the-badge&color=3b82f6&label=Release" alt="Latest Release" />
  </a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10/11 x64" />
  <img src="https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 10" />
  <img src="https://img.shields.io/badge/Avalonia%20UI-11.3-8B44AC?style=for-the-badge" alt="Avalonia UI 11" />
  <a href="LICENSE">
    <img src="https://img.shields.io/github/license/aozora-kenzu/UniDevUI-Portable?style=for-the-badge&color=10b981&label=License" alt="MIT License" />
  </a>
  <a href="https://github.com/aozora-kenzu/UniDevUI-Portable/releases">
    <img src="https://img.shields.io/github/downloads/aozora-kenzu/UniDevUI-Portable/total?style=for-the-badge&color=f59e0b&label=Downloads" alt="GitHub Downloads" />
  </a>
</p>

<br />

<img src="docs/screenshots/runtimes.png" alt="UniDevUI v2 Main Workspace" width="900" />

</div>

---

## Overview

**UniDevUI v2** is a fast, portable Windows desktop utility designed for developers who want clean, reproducible environments without OS registry clutter. Version 2 is rebuilt natively from the ground up on **.NET 10** and **Avalonia UI 11**, delivering an ultra-crisp Zed-inspired Master-Detail workspace with zero embedded browser (no WebView2 overhead).

Install and switch portable language runtimes, bootstrap 10 CLI package managers cleanly under HKCU User `PATH`, manage curated Windows apps via Winget + ConPTY progress streaming, review cross-ecosystem updates selectively, and run automated background checks directly from the System Tray.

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
  Left navigation rail, clean master data tables with ellipsis truncation, docked right-hand Inspector panel, collapsible bottom Terminal Drawer, and persistent window size/maximized state restore.
- **Sequential Operation Queue with Live Transfer Metrics**
  All runtime downloads, Winget installs, and ecosystem updates run in strict sequential order—never concurrently—displaying app icons, progress bars, live download speeds, cancel controls, and automatic 2-second dismiss after completion.
- **Portable Runtimes & Safe HKCU User `PATH` Manager**
  Versioned archive extraction (`.zip`, `.tar.gz`, `.tar.xz`, `.7z`) to your chosen output folder (`C:\AppPath` by default), live LTS version probing, and a full User `PATH` inspector to reorder, inspect, or clean broken/duplicate entries.
- **11-Ecosystem Unified Search & Multi-Manager Updates**
  Real-time parallel search across **Winget, Scoop, Chocolatey, npm, pnpm, Bun, uv, pip, Cargo, .NET Tool, and PSGallery (PS7)** ranked by relevance, plus selective row checkboxes (`Update All` / `Update Selected`) and update policies (*Skip Version*, *Pause 7 Days*, *Ignore / Winget Pin*).
- **UAC Administrator Confirmation Guard**
  Automatically detects packages requiring UAC elevation (e.g., Chocolatey, VS Build Tools, elevated Winget installers) *before* downloading and prompts a clean modal dialog to **Restart as Administrator** seamlessly with single-instance handoff.
- **Winget WinINet Accelerator & System Tray Updates**
  One-click toggle for Winget's fast `wininet` downloader in `Configs`, configurable background check interval (`Off`, `15 min` to `24 hours`), dynamic amber tray icon badge + tooltip counter, and Windows desktop toast notifications when hidden in the tray.
- **Rich Local & Remote App Icon Pipeline**
  Loads dark-theme-normalized vector SVGs (including Figma `mask-type:alpha` fix and `D:\thesvg` support), bundled assets, UniGetUI icon database URLs, and crisp monogram fallbacks with persistent disk caching.
- **Dedicated Logs View & Portable Self-Updater**
  Full-page searchable `Logs` workspace with level filters (`INFO`, `OK`, `WARN`, `ERROR`, `CMD`) and clipboard copy, plus built-in GitHub Releases portable self-update & restart targeting [`aozora-kenzu/UniDevUI-Portable`](https://github.com/aozora-kenzu/UniDevUI-Portable).

---

## Supported Ecosystems

| Category | Included Runtimes, Tools & Managers |
| :--- | :--- |
| **Core Runtimes & Stack** | Node.js (LTS), PHP (NTS x64), Composer, Go, Git Portable (MinGit), PocketBase, SQLite Tools, Python (Standalone), .NET SDK (LTS), Rust Toolchain (MSVC), WinLibs GCC (MinGW-w64), CMake, 7-Zip CLI |
| **CLI & SDK Bootstrap** | Wails CLI v2, Wails CLI v3, Tauri CLI (`cargo-tauri`), Visual Studio Build Tools 2022, Microsoft Edge WebView2 Runtime |
| **Package Managers** | Scoop, Chocolatey, npm, pnpm, Bun, uv (Astral), pip, Cargo, .NET Global Tool, PSGallery (PowerShell 7) |
| **Windows Apps Catalog** | 27+ curated essentials configured in `data/essentials.conf` (Winget & MS Store sources) plus live multi-manager package discovery |

---

## Portable Setup & Directory Layout

Download the portable `UniDevUI.exe` from the [Releases](https://github.com/aozora-kenzu/UniDevUI-Portable/releases) page and place it in any writable folder (e.g., `D:\Tools\UniDevUI\`).

On first launch, `data/packages.conf`, `data/essentials.conf`, and `data/ignored_updates.conf` are automatically generated inside the portable `data/` folder alongside `UniDevUI.exe` (with automatic migration from legacy root `.conf` files):

```text
UniDevUI/
├── UniDevUI.exe
└── data/
    ├── packages.conf          # Portable runtime versions & download URLs
    ├── essentials.conf        # Curated Windows apps catalog (Winget / MS Store)
    └── ignored_updates.conf   # Skipped versions, 7-day pauses & Winget pins
```

Application preferences, size probes, icon database metadata, and cached thumbnails are stored separately under `%APPDATA%\UniDevUI\`:
- `settings.json` — UI language (`en`/`id`), output path, close-to-tray behavior, background check interval, window geometry
- `size_cache.json` & `icon_database_v2.json` — cached package download sizes & UniGetUI icon/screenshot index
- `icon_cache\` — decoded PNG/SVG thumbnail cache

---

## Build, Test & Publish from Source

### Prerequisites
- [Windows 10 / 11 (x64)](https://www.microsoft.com/windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Run Tests & Build
```powershell
dotnet test --configuration Release
dotnet build src\UniDevUI.App\UniDevUI.App.csproj -c Release
```

### Publish Single-File Portable Executable
Framework-dependent single-file (`dist\win-x64\UniDevUI.exe`, requires .NET 10 Desktop Runtime on target PC):
```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

Self-contained single-file (bundled .NET 10 runtime, runs standalone on clean Windows 10/11):
```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1 -SelfContained
```

---

## Solution Architecture

```text
UniDevUI_v2/
├── src/
│   ├── UniDevUI.Core/         # Pure .NET 10 services: Archives, Winget/ConPTY, 11 PkgMgrs, PATH, Configs, Updater, Notifications
│   └── UniDevUI.App/          # Avalonia UI 11 MVVM desktop app, Zed theme resources, bundled Ioskeley Mono & SVG icons, TrayIcon
├── tests/
│   └── UniDevUI.Core.Tests/   # Offline xUnit verification suite (parsers, relevance ranking, SVG normalization, config migration, updater)
└── scripts/
    └── publish.ps1            # Single-file win-x64 release publisher
```

---

## Support & Links

- **Developer:** AKZ Team (`aozora@botsec.dev`)
- **Website:** [https://botsec.dev](https://botsec.dev)
- **Telegram:** [@AozoraKZ](https://t.me/AozoraKZ)
- **Repository:** [aozora-kenzu/UniDevUI-Portable](https://github.com/aozora-kenzu/UniDevUI-Portable)

---

## License

This project is licensed under the **MIT License** — see the [LICENSE](LICENSE) file for full details.
