using System.Text;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static class PackagesConfigService
{
    public static string ConfigPath(string appDir) => Path.Combine(appDir, "data", "packages.conf");

    public static string EnsureConfig(string appDir)
    {
        var confPath = ConfigPath(appDir);
        Directory.CreateDirectory(Path.GetDirectoryName(confPath)!);

        if (!File.Exists(confPath))
        {
            var legacyPath = Path.Combine(appDir, "packages.conf");
            if (File.Exists(legacyPath))
            {
                File.Move(legacyPath, confPath);
            }
            else
            {
                File.WriteAllText(confPath, DefaultPackagesConf(), new UTF8Encoding(false));
            }
        }
        return confPath;
    }

    public static (List<AppPackage> Packages, List<string> Warnings) ParseFile(string confPath)
    {
        var content = File.ReadAllText(confPath);
        return ParseString(content);
    }

    public static (List<AppPackage> Packages, List<string> Warnings) ParseString(string content)
    {
        var packages = new List<AppPackage>();
        var warnings = new List<string>();
        AppPackage? current = null;

        void FlushCurrent()
        {
            if (current is null)
            {
                return;
            }
            if (string.IsNullOrWhiteSpace(current.Name))
            {
                current.Name = current.Id;
            }
            if (string.IsNullOrWhiteSpace(current.Category))
            {
                current.Category = "core";
            }
            if (string.IsNullOrWhiteSpace(current.LtsProvider))
            {
                current.LtsProvider = "manual";
            }
            packages.Add(current);
            current = null;
        }

        var lines = content.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var lineNum = i + 1;
            var line = lines[i].Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith(';') || line == "---")
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                FlushCurrent();
                var id = line[1..^1].Trim();
                if (string.IsNullOrEmpty(id))
                {
                    warnings.Add($"Line {lineNum}: empty section ID ignored");
                    continue;
                }
                current = new AppPackage { Id = id, Category = "core", LtsProvider = "manual" };
                continue;
            }

            if (current is null)
            {
                warnings.Add($"Line {lineNum}: key outside [app_id] block ignored");
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                warnings.Add($"Line {lineNum}: invalid format (missing '=')");
                continue;
            }

            var key = line[..eqIdx].Trim();
            var val = line[(eqIdx + 1)..].Trim();
            var lowerKey = key.ToLowerInvariant();

            switch (lowerKey)
            {
                case "name":
                    current.Name = val;
                    break;
                case "category":
                    current.Category = val.ToLowerInvariant();
                    break;
                case "bin_subdir":
                    current.BinSubdir = val;
                    break;
                case "binary":
                    current.Binary = val;
                    break;
                case "lts_provider":
                    current.LtsProvider = val.ToLowerInvariant();
                    break;
                case "description":
                    current.Description = val;
                    break;
                default:
                    if (lowerKey.StartsWith("version ", StringComparison.Ordinal))
                    {
                        var ver = key["version ".Length..].Trim();
                        if (string.IsNullOrEmpty(ver) || !IsLikelyUrl(val))
                        {
                            warnings.Add($"Line {lineNum}: invalid version or URL");
                            continue;
                        }
                        current.Versions.Add(new VersionEntry(ver, val));
                    }
                    else if (IsLikelyUrl(val))
                    {
                        var ver = key.TrimStart('*');
                        var dashIdx = ver.IndexOf('-');
                        if (dashIdx >= 0 && dashIdx + 1 < ver.Length)
                        {
                            ver = ver[(dashIdx + 1)..];
                        }
                        current.Versions.Add(new VersionEntry(ver, val));
                    }
                    break;
            }
        }

        FlushCurrent();
        return (packages, warnings);
    }

    public static List<string> SyncMissingDefaults(string confPath)
    {
        var (existingPkgs, _) = ParseFile(confPath);
        var existingIds = new HashSet<string>(existingPkgs.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);

        var rawBlocks = ParseRawBlocks(DefaultPackagesConf());
        var added = new List<string>();
        var appendText = new StringBuilder();

        foreach (var blk in rawBlocks)
        {
            if (existingIds.Contains(blk.Id))
            {
                continue;
            }
            added.Add(blk.Id);
            appendText.Append("\r\n\r\n");
            appendText.Append(string.Join("\r\n", blk.Lines));
        }

        if (added.Count == 0)
        {
            return added;
        }

        var existingRaw = File.ReadAllText(confPath).TrimEnd('\r', '\n');
        var combined = existingRaw + appendText + "\r\n";
        File.WriteAllText(confPath, combined, new UTF8Encoding(false));
        return added;
    }

    public static void UpdateVersionsInFile(string confPath, IReadOnlyDictionary<string, List<VersionEntry>> updatedById)
    {
        var raw = File.ReadAllText(confPath);
        var normalizedMap = new Dictionary<string, List<VersionEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in updatedById)
        {
            normalizedMap[kv.Key] = kv.Value;
        }

        var lines = raw.Replace("\r\n", "\n").Split('\n');
        var outLines = new List<string>(lines.Length);
        var currentId = string.Empty;
        var wroteUpdatedForSection = false;

        void EmitVersions(string appId)
        {
            if (!normalizedMap.TryGetValue(appId, out var versions))
            {
                return;
            }
            foreach (var v in versions)
            {
                outLines.Add($"version {v.Version} = {v.Url}");
            }
        }

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                if (!string.IsNullOrEmpty(currentId) && !wroteUpdatedForSection)
                {
                    EmitVersions(currentId);
                }
                currentId = trimmed[1..^1].Trim();
                wroteUpdatedForSection = false;
                outLines.Add(line);
                continue;
            }

            if (!string.IsNullOrEmpty(currentId) && normalizedMap.ContainsKey(currentId) && IsVersionLine(trimmed))
            {
                if (!wroteUpdatedForSection)
                {
                    EmitVersions(currentId);
                    wroteUpdatedForSection = true;
                }
                continue;
            }

            outLines.Add(line);
        }

        if (!string.IsNullOrEmpty(currentId) && !wroteUpdatedForSection)
        {
            EmitVersions(currentId);
        }

        var content = string.Join("\r\n", outLines);
        File.WriteAllText(confPath, content, new UTF8Encoding(false));
    }

    private static bool IsVersionLine(string trimmed)
    {
        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#') || trimmed.StartsWith(';'))
        {
            return false;
        }
        var eqIdx = trimmed.IndexOf('=');
        if (eqIdx <= 0)
        {
            return false;
        }
        var key = trimmed[..eqIdx].Trim();
        var val = trimmed[(eqIdx + 1)..].Trim();
        return key.StartsWith("version ", StringComparison.OrdinalIgnoreCase) || IsLikelyUrl(val);
    }

    private sealed record RawBlock(string Id, List<string> Lines);

    private static List<RawBlock> ParseRawBlocks(string content)
    {
        var blocks = new List<RawBlock>();
        RawBlock? current = null;

        void Flush()
        {
            if (current is null)
            {
                return;
            }
            while (current.Lines.Count > 0 && string.IsNullOrWhiteSpace(current.Lines[^1]))
            {
                current.Lines.RemoveAt(current.Lines.Count - 1);
            }
            blocks.Add(current);
            current = null;
        }

        foreach (var line in content.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                Flush();
                var id = trimmed[1..^1].Trim();
                current = new RawBlock(id, [line]);
                continue;
            }
            current?.Lines.Add(line);
        }

        Flush();
        return blocks;
    }

    private static bool IsLikelyUrl(string s)
    {
        var lower = s.Trim().ToLowerInvariant();
        return lower.StartsWith("https://", StringComparison.Ordinal) || lower.StartsWith("http://", StringComparison.Ordinal);
    }

    public static string DefaultPackagesConf() => """
        # ==============================================================================
        # UniDevUI - Portable Packages Configuration
        # ==============================================================================
        # File ini tersimpan di folder tempat UniDevUI.exe berada.
        # Edit file ini dengan Notepad, simpan, lalu klik tombol "Reload" di UniDevUI.
        # Semua hasil ekstrak akan disatukan ke folder Output Path pilihan Anda (default: C:\AppPath\<app_id>\<version>\).
        #
        # Format setiap blok aplikasi:
        #   [app_id]
        #   name = Nama Tampilan
        #   category = core | stack
        #   bin_subdir = (kosong jika .exe di root, atau isi subfolder misal: bin / cmd)
        #   binary = nama_executable.exe (untuk mendeteksi konflik PATH Windows)
        #   lts_provider = nodejs | php | composer | go | git | pocketbase | sqlite | python | dotnet | rust-msvc | rust-gnu | winlibs | cmake | 7zip | manual
        #   description = Keterangan singkat
        #   version <versi> = <url_archive>
        # ==============================================================================

        [node]
        name = Node.js (LTS)
        category = core
        bin_subdir =
        binary = node.exe
        lts_provider = nodejs
        description = JavaScript runtime (otomatis filter hanya jalur LTS resmi)
        version 26.13.1 = https://nodejs.org/dist/v26.13.1/node-v26.13.1-win-x64.zip
        version 24.22.3 = https://nodejs.org/dist/v24.22.3/node-v24.22.3-win-x64.zip
        version 22.23.5 = https://nodejs.org/dist/v22.23.5/node-v22.23.5-win-x64.zip

        [php]
        name = PHP (NTS x64)
        category = core
        bin_subdir =
        binary = php.exe
        lts_provider = php
        description = PHP Windows Non-Thread-Safe (CLI & FastCGI)
        version 8.5.13 = https://windows.php.net/downloads/releases/php-8.5.13-nts-Win32-vs17-x64.zip
        version 8.4.28 = https://windows.php.net/downloads/releases/php-8.4.28-nts-Win32-vs17-x64.zip
        version 8.3.37 = https://windows.php.net/downloads/releases/php-8.3.37-nts-Win32-vs16-x64.zip

        [composer]
        name = Composer
        category = core
        bin_subdir =
        binary = composer.bat
        lts_provider = composer
        description = PHP dependency manager (auto-buat composer.bat wrapper)
        version 2.11.3 = https://getcomposer.org/download/2.11.3/composer.phar
        version 2.2.33 = https://getcomposer.org/download/2.2.33/composer.phar

        [go]
        name = Go (Golang)
        category = core
        bin_subdir = bin
        binary = go.exe
        lts_provider = go
        description = Go compiler & toolchain (stabil aktif)
        version 1.27.4 = https://go.dev/dl/go1.27.4.windows-amd64.zip
        version 1.26.11 = https://go.dev/dl/go1.26.11.windows-amd64.zip

        [git]
        name = Git Portable (MinGit)
        category = core
        bin_subdir = cmd
        binary = git.exe
        lts_provider = git
        description = Git for Windows portable archive
        version 2.56.1 = https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.1/MinGit-2.56.1-64-bit.zip

        [pocketbase]
        name = PocketBase
        category = core
        bin_subdir =
        binary = pocketbase.exe
        lts_provider = pocketbase
        description = Open source Go backend in 1 file
        version 0.40.6 = https://github.com/pocketbase/pocketbase/releases/download/v0.40.6/pocketbase_0.40.6_windows_amd64.zip

        [sqlite]
        name = SQLite Tools
        category = core
        bin_subdir =
        binary = sqlite3.exe
        lts_provider = sqlite
        description = SQLite CLI shell (sqlite3.exe), sqldiff & analyzer portable
        version 3.54.1 = https://sqlite.org/2026/sqlite-tools-win-x64-3540100.zip

        [python]
        name = Python (Standalone)
        category = core
        bin_subdir =
        binary = python.exe
        lts_provider = python
        description = CPython portable build by Astral (includes pip & venv)
        version 3.15.2 = https://github.com/astral-sh/python-build-standalone/releases/download/20261124/cpython-3.15.2%2B20261124-x86_64-pc-windows-msvc-install_only_stripped.tar.gz
        version 3.14.10 = https://github.com/astral-sh/python-build-standalone/releases/download/20261124/cpython-3.14.10%2B20261124-x86_64-pc-windows-msvc-install_only_stripped.tar.gz
        version 3.13.18 = https://github.com/astral-sh/python-build-standalone/releases/download/20261124/cpython-3.13.18%2B20261124-x86_64-pc-windows-msvc-install_only_stripped.tar.gz
        version 3.12.16 = https://github.com/astral-sh/python-build-standalone/releases/download/20261124/cpython-3.12.16%2B20261124-x86_64-pc-windows-msvc-install_only_stripped.tar.gz

        [dotnet]
        name = .NET SDK (LTS)
        category = stack
        bin_subdir =
        binary = dotnet.exe
        lts_provider = dotnet
        description = .NET SDK jalur LTS resmi (portal portable zip)
        version 10.0.404 = https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip

        [rust]
        name = Rust Toolchain (MSVC)
        category = stack
        bin_subdir = bin
        binary = rustc.exe
        lts_provider = rust-msvc
        description = rustc + cargo standalone archive (ganti lts_provider = rust-gnu jika tanpa VS Build Tools)
        version 1.100.0 = https://static.rust-lang.org/dist/2026-11-12/rust-1.100.0-x86_64-pc-windows-msvc.tar.gz

        [gcc]
        name = WinLibs GCC (MinGW-w64)
        category = stack
        bin_subdir = bin
        binary = gcc.exe
        lts_provider = winlibs
        description = Portable GCC, G++, LLVM & MinGW-w64 UCRT toolchain
        version 16.2.0 = https://github.com/brechtsanders/winlibs_mingw/releases/download/16.2.0posix-23.1.3-14.0.0-ucrt-r3/winlibs-x86_64-posix-seh-gcc-16.2.0-llvm-23.1.3-mingw-w64ucrt-14.0.0-r3.zip

        [cmake]
        name = CMake
        category = stack
        bin_subdir = bin
        binary = cmake.exe
        lts_provider = cmake
        description = Cross-platform C/C++ build system generator
        version 4.5.1 = https://github.com/Kitware/CMake/releases/download/v4.5.1/cmake-4.5.1-windows-x86_64.zip

        [7zip]
        name = 7-Zip CLI
        category = stack
        bin_subdir =
        binary = 7zr.exe
        lts_provider = 7zip
        description = Standalone 7zr.exe CLI archiver (disertai wrapper 7z.bat)
        version 26.06 = https://github.com/ip7z/7zip/releases/download/26.06/7zr.exe
        """.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n";
}
