using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static partial class ToolsService
{
    public const string Vs2022BootstrapUrl = "https://aka.ms/vs/17/release/vs_BuildTools.exe";
    public const string Vs2026BootstrapUrl = "https://aka.ms/vs/stable/vs_buildtools.exe";
    public const string VsBootstrapUrl = Vs2022BootstrapUrl;
    public const string WebView2WingetId = "Microsoft.EdgeWebView2Runtime";

    public const string VsBuildTools2022WingetId = "Microsoft.VisualStudio.2022.BuildTools";
    public const string VsBuildTools2026WingetId = "Microsoft.VisualStudio.BuildTools";
    public const string VsBuildToolsRecommendedOverride =
        "--wait --passive --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended";

    private const string Vs2022ChannelUrl = "https://aka.ms/vs/17/release/channel";
    private const string Vs2026ChannelUrl = "https://aka.ms/vs/stable/channel";
    private const string WebView2BootstrapUrl = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    private const string BunWinZipUrl = "https://github.com/oven-sh/bun/releases/latest/download/bun-windows-x64.zip";
    private const string UvWinZipUrl = "https://github.com/astral-sh/uv/releases/latest/download/uv-x86_64-pc-windows-msvc.zip";
    private const string CargoBinstallWinX64ZipUrl = "https://github.com/cargo-bins/cargo-binstall/releases/latest/download/cargo-binstall-x86_64-pc-windows-msvc.zip";
    private const string CargoBinstallWinArm64ZipUrl = "https://github.com/cargo-bins/cargo-binstall/releases/latest/download/cargo-binstall-aarch64-pc-windows-msvc.zip";
    private const string PnpmWinExeUrl = "https://github.com/pnpm/pnpm/releases/latest/download/pnpm-win-x64.exe";
    private const string ScoopInstallUrl = "https://get.scoop.sh";
    private const string ChocoInstallUrl = "https://community.chocolatey.org/install.ps1";

    private static readonly TimeSpan StatusCacheMaxAge = TimeSpan.FromSeconds(20);
    private static readonly HttpClient ToolHttpClient = CreateToolHttpClient();
    private static readonly ConcurrentDictionary<string, string> ToolLatestCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly object StatusCacheLock = new();
    private static List<ToolStatus>? _cachedStatuses;
    private static DateTime _cachedStatusAtUtc;
    private static string _cachedStatusDir = string.Empty;

    private static readonly string[] PipBinaryNames =
    [
        "pip.exe", "pip.bat", "pip.cmd",
        "pip3.exe", "pip3.bat", "pip3.cmd",
    ];

    private static HttpClient CreateToolHttpClient() =>
        HttpClientFactory.Create(TimeSpan.FromSeconds(15), "UniDevUI/2.0 (Version Check)");

    [GeneratedRegex(@"v?(\d+\.\d+(?:\.\d+)*)")]
    private static partial Regex CleanVersionRegex();

    public static void InvalidateStatusCache()
    {
        lock (StatusCacheLock)
        {
            _cachedStatuses = null;
            _cachedStatusAtUtc = DateTime.MinValue;
            _cachedStatusDir = string.Empty;
        }
    }

    public static async Task<List<ToolStatus>> ListToolStatusesAsync(string baseDir, CancellationToken ct = default)
    {
        List<ToolStatus>? list = null;
        lock (StatusCacheLock)
        {
            if (_cachedStatuses is not null &&
                _cachedStatuses.Count > 0 &&
                string.Equals(_cachedStatusDir, baseDir, StringComparison.OrdinalIgnoreCase) &&
                DateTime.UtcNow - _cachedStatusAtUtc < StatusCacheMaxAge)
            {
                list = CloneStatuses(_cachedStatuses);
            }
        }

        if (list is null)
        {
            list = await DetectAllToolsConcurrentlyAsync(baseDir, ct).ConfigureAwait(false);
            lock (StatusCacheLock)
            {
                _cachedStatuses = CloneStatuses(list);
                _cachedStatusAtUtc = DateTime.UtcNow;
                _cachedStatusDir = baseDir;
            }
        }

        var curPath = PathManagerService.EffectiveProcessPath();
        foreach (var st in list)
        {
            if (st.Installed && !string.IsNullOrEmpty(st.BinDir))
            {
                st.InPath = PathContainsDir(curPath, st.BinDir);
            }

            if (st.Variants.Count > 0)
            {
                foreach (var v in st.Variants)
                {
                    if (ToolLatestCache.TryGetValue($"{st.Id}:{v.Key}", out var vLatest))
                    {
                        v.LatestVersion = vLatest;
                    }
                    else if (ToolLatestCache.TryGetValue(st.Id, out var fallbackLatest) &&
                             string.Equals(v.Key, st.DefaultVariant, StringComparison.OrdinalIgnoreCase))
                    {
                        v.LatestVersion = fallbackLatest;
                    }
                    v.VersionStatus = ComputeToolStatus(v.Installed, v.RawVersion, v.LatestVersion);
                }

                var activeVariant = st.Variants.FirstOrDefault(v => string.Equals(v.Key, st.DefaultVariant, StringComparison.OrdinalIgnoreCase))
                    ?? st.Variants[0];
                st.Installed = activeVariant.Installed;
                st.Version = activeVariant.Version;
                st.RawVersion = activeVariant.RawVersion;
                st.LatestVersion = activeVariant.LatestVersion;
                st.VersionStatus = activeVariant.VersionStatus;
                st.Location = activeVariant.Location;
                st.CommandHint = activeVariant.CommandHint;
            }
            else
            {
                if (ToolLatestCache.TryGetValue(st.Id, out var latest))
                {
                    st.LatestVersion = latest;
                }
                st.VersionStatus = ComputeToolStatus(st.Installed, st.RawVersion, st.LatestVersion);
            }
        }

        return list;
    }

    public static async Task<Dictionary<string, string>> RefreshLatestToolVersionsAsync(
        BiLogger? log,
        CancellationToken ct = default)
    {
        var fetchers = new Dictionary<string, Func<CancellationToken, Task<string>>>(StringComparer.OrdinalIgnoreCase)
        {
            ["wails2"] = c => FetchGoProxyLatestAsync("https://proxy.golang.org/github.com/wailsapp/wails/v2/@latest", c),
            ["wails3"] = c => FetchGoProxyLatestAsync("https://proxy.golang.org/github.com/wailsapp/wails/v3/@latest", c),
            ["tauri"] = FetchCratesTauriLatestAsync,
            ["vsbuildtools:2026"] = c => FetchVSBuildToolsLatestAsync(Vs2026ChannelUrl, c),
            ["vsbuildtools:2022"] = c => FetchVSBuildToolsLatestAsync(Vs2022ChannelUrl, c),
            ["webview2"] = FetchWebView2LatestAsync,
            ["scoop"] = c => FetchGitHubLatestTagAsync("https://api.github.com/repos/ScoopInstaller/Scoop/releases/latest", c),
            ["choco"] = c => FetchGitHubLatestTagAsync("https://api.github.com/repos/chocolatey/choco/releases/latest", c),
            ["bun"] = c => FetchGitHubLatestTagAsync("https://api.github.com/repos/oven-sh/bun/releases/latest", c),
            ["uv"] = c => FetchGitHubLatestTagAsync("https://api.github.com/repos/astral-sh/uv/releases/latest", c),
            ["npm"] = c => FetchNpmRegistryLatestAsync("https://registry.npmjs.org/npm/latest", c),
            ["pnpm"] = c => FetchNpmRegistryLatestAsync("https://registry.npmjs.org/pnpm/latest", c),
            ["pip"] = FetchPypiPipLatestAsync,
            ["psgallery"] = c => FetchGitHubLatestTagAsync("https://api.github.com/repos/PowerShell/PowerShell/releases/latest", c),
        };

        var results = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tasks = fetchers.Select(async kv =>
        {
            try
            {
                var raw = await kv.Value(ct).ConfigureAwait(false);
                var clean = NormalizeToolVersion(raw);
                if (!string.IsNullOrEmpty(clean))
                {
                    results[kv.Key] = clean;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log?.Invoke("WARN",
                    $"[{kv.Key}] failed to check latest version: {ex.Message}",
                    $"[{kv.Key}] gagal cek versi terbaru: {ex.Message}");
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        foreach (var kv in results)
        {
            ToolLatestCache[kv.Key] = kv.Value;
        }
        if (results.TryGetValue("vsbuildtools:2026", out var vs26))
        {
            ToolLatestCache["vsbuildtools"] = vs26;
        }
        else if (results.TryGetValue("vsbuildtools:2022", out var vs22))
        {
            ToolLatestCache["vsbuildtools"] = vs22;
        }
        return new Dictionary<string, string>(results, StringComparer.OrdinalIgnoreCase);
    }

    public static async Task InstallToolAsync(
        string toolId,
        string mode,
        string baseDir,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct = default,
        string? variant = null,
        CargoExecutionOptions? cargoOptions = null)
    {
        var normMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (normMode is not ("update" or "fix"))
        {
            normMode = "install";
        }

        try
        {
            switch ((toolId ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "wails2":
                    await InstallGoToolAsync(baseDir, normMode, "github.com/wailsapp/wails/v2/cmd/wails@latest", "wails.exe", log, ct).ConfigureAwait(false);
                    break;
                case "wails3":
                    await InstallGoToolAsync(baseDir, normMode, "github.com/wailsapp/wails/v3/cmd/wails3@latest", "wails3.exe", log, ct).ConfigureAwait(false);
                    break;
                case "tauri":
                    await InstallCargoTauriAsync(baseDir, normMode, cargoOptions, log, ct).ConfigureAwait(false);
                    break;
                case "cargo-binstall":
                    await InstallCargoBinstallAsync(baseDir, log, onProgress, ct).ConfigureAwait(false);
                    break;
                case "vsbuildtools":
                    await InstallVSBuildToolsAsync(baseDir, normMode, variant, log, onProgress, ct).ConfigureAwait(false);
                    break;
                case "webview2":
                    await InstallWebView2Async(baseDir, normMode, log, onProgress, ct).ConfigureAwait(false);
                    break;
                case "scoop":
                    await InstallScoopAsync(baseDir, normMode, log, ct).ConfigureAwait(false);
                    break;
                case "choco":
                    await InstallChocolateyAsync(baseDir, normMode, log, ct).ConfigureAwait(false);
                    break;
                case "npm":
                    await InstallNpmCliAsync(baseDir, normMode, log, ct).ConfigureAwait(false);
                    break;
                case "pnpm":
                    await InstallPnpmCliAsync(baseDir, normMode, log, onProgress, ct).ConfigureAwait(false);
                    break;
                case "bun":
                    await InstallBunCliAsync(baseDir, log, onProgress, ct).ConfigureAwait(false);
                    break;
                case "uv":
                    await InstallUvCliAsync(baseDir, log, onProgress, ct).ConfigureAwait(false);
                    break;
                case "pip":
                    await InstallPipCliAsync(baseDir, normMode, log, ct).ConfigureAwait(false);
                    break;
                case "cargo":
                    await InstallCargoCliAsync(baseDir, log, ct).ConfigureAwait(false);
                    break;
                case "dotnet":
                    InstallDotnetCli(baseDir);
                    break;
                case "psgallery":
                    await InstallPSGalleryCliAsync(baseDir, normMode, log, ct).ConfigureAwait(false);
                    break;
                default:
                    throw new ArgumentException($"Unknown tool: {toolId}", nameof(toolId));
            }
        }
        finally
        {
            InvalidateStatusCache();
        }
    }

    public static string BuildMergedEnvPath(string baseDir)
    {
        var effective = PathManagerService.EffectiveProcessPath();
        var extraDirs = FindInstalledAppBinDirs(baseDir);
        if (extraDirs.Count == 0)
        {
            return effective;
        }
        var prefix = string.Join(";", extraDirs);
        return string.IsNullOrEmpty(effective) ? prefix : $"{prefix};{effective}";
    }

    public static bool IsProcessElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static string NormalizeToolVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }
        var m = CleanVersionRegex().Match(raw.Trim());
        return m.Success ? m.Groups[1].Value : string.Empty;
    }

    public static string ParseScoopVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) ||
                trimmed.StartsWith("current scoop version", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var v = NormalizeToolVersion(trimmed);
            if (!string.IsNullOrEmpty(v))
            {
                return v;
            }
        }
        return NormalizeToolVersion(raw);
    }

    public static (string Version, string InstallerUrl) ParseWingetShowVersionAndUrl(string? raw)
    {
        var version = string.Empty;
        var installerUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (version, installerUrl);
        }

        var normalized = raw.Replace("\r\n", "\n");
        foreach (var rawLine in normalized.Split('\n'))
        {
            var line = rawLine;
            var crIdx = line.LastIndexOf('\r');
            if (crIdx >= 0)
            {
                line = line[(crIdx + 1)..];
            }
            var trimmed = line.Trim();
            var colon = trimmed.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }
            var key = trimmed[..colon].Trim().ToLowerInvariant();
            var val = trimmed[(colon + 1)..].Trim();
            if (key == "version" && string.IsNullOrEmpty(version))
            {
                version = val;
            }
            else if (key == "installer url" && string.IsNullOrEmpty(installerUrl))
            {
                installerUrl = val;
            }
        }

        return (version, installerUrl);
    }

    public static string ComputeToolStatus(bool installed, string? rawVersion, string? latestVersion)
    {
        if (!installed)
        {
            return "not_installed";
        }
        if (string.IsNullOrWhiteSpace(rawVersion) || string.IsNullOrWhiteSpace(latestVersion))
        {
            return "unknown";
        }
        var cmp = PathManagerService.CompareSemver(rawVersion, latestVersion);
        return cmp switch
        {
            0 => "uptodate",
            < 0 => "outdated",
            _ => "ahead",
        };
    }

    private static async Task<List<ToolStatus>> DetectAllToolsConcurrentlyAsync(string baseDir, CancellationToken ct)
    {
        Func<CancellationToken, Task<ToolStatus>>[] detectors =
        [
            DetectWailsV2Async,
            DetectWailsV3Async,
            DetectTauriCliAsync,
            DetectVSBuildToolsAsync,
            _ => Task.FromResult(DetectWebView2()),
            DetectScoopAsync,
            DetectChocoAsync,
            c => DetectNpmAsync(baseDir, c),
            c => DetectPnpmAsync(baseDir, c),
            DetectBunAsync,
            DetectUvAsync,
            c => DetectPipAsync(baseDir, c),
            c => DetectCargoAsync(baseDir, c),
            c => DetectDotnetAsync(baseDir, c),
            DetectPSGalleryAsync,
        ];

        var results = new ToolStatus[detectors.Length];
        using var sem = new SemaphoreSlim(4);

        var tasks = Enumerable.Range(0, detectors.Length).Select(async idx =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                results[idx] = await detectors[idx](ct).ConfigureAwait(false);
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return [.. results];
    }

    private static async Task<ToolStatus> DetectWailsV2Async(CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "wails2",
            Name = "Wails CLI v2",
            Category = "cli",
            Description = "Build desktop Go + WebView2 apps (wails.exe)",
            CommandHint = "go install github.com/wailsapp/wails/v2/cmd/wails@latest",
            Requires = "Go",
            InPath = true,
        };
        var exe = FindGoBinTool("wails.exe");
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectWailsV3Async(CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "wails3",
            Name = "Wails CLI v3",
            Category = "cli",
            Description = "Next-gen Wails CLI (wails3.exe)",
            CommandHint = "go install github.com/wailsapp/wails/v3/cmd/wails3@latest",
            Requires = "Go",
            InPath = true,
        };
        var exe = FindGoBinTool("wails3.exe");
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectTauriCliAsync(CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "tauri",
            Name = "Tauri CLI (cargo-tauri)",
            Category = "cli",
            Description = "Build Rust + WebView2 desktop apps (cargo tauri)",
            CommandHint = "cargo install tauri-cli",
            Requires = "Rust + VS Build Tools",
            InPath = true,
        };
        var exe = FindCargoBinTool("cargo-tauri.exe");
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["tauri", "--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    public sealed record VsBuildToolsSpec(
        string Variant,
        string Label,
        string DisplayName,
        string WingetId,
        string BootstrapUrl,
        string BootstrapFileName,
        string ChannelUrl,
        string MajorPrefix,
        string CommandHint,
        string OverrideArgs);

    public sealed record VsWhereInfo(
        string DisplayName,
        string ProductId,
        string InstallationPath,
        string InstallationVersion,
        string CatalogDisplayVersion);

    public static VsBuildToolsSpec ResolveVsBuildToolsSpec(string? variant)
    {
        var norm = (variant ?? string.Empty).Trim().ToLowerInvariant();
        if (norm is "2022" or "17" or "v17" or "vs2022")
        {
            return new VsBuildToolsSpec(
                Variant: "2022",
                Label: "Visual Studio 2022 (v17)",
                DisplayName: "Visual Studio Build Tools 2022",
                WingetId: VsBuildTools2022WingetId,
                BootstrapUrl: Vs2022BootstrapUrl,
                BootstrapFileName: "vs_BuildTools_2022.exe",
                ChannelUrl: Vs2022ChannelUrl,
                MajorPrefix: "17.",
                CommandHint: $"winget install {VsBuildTools2022WingetId} (VCTools + Recommended)",
                OverrideArgs: VsBuildToolsRecommendedOverride);
        }

        return new VsBuildToolsSpec(
            Variant: "2026",
            Label: "Visual Studio 2026 (v18)",
            DisplayName: "Visual Studio Build Tools 2026",
            WingetId: VsBuildTools2026WingetId,
            BootstrapUrl: Vs2026BootstrapUrl,
            BootstrapFileName: "vs_BuildTools_2026.exe",
            ChannelUrl: Vs2026ChannelUrl,
            MajorPrefix: "18.",
            CommandHint: $"winget install {VsBuildTools2026WingetId} (VCTools + Recommended)",
            OverrideArgs: VsBuildToolsRecommendedOverride);
    }

    private static async Task<ToolStatus> DetectVSBuildToolsAsync(CancellationToken ct)
    {
        var spec2026 = ResolveVsBuildToolsSpec("2026");
        var spec2022 = ResolveVsBuildToolsSpec("2022");

        var st = new ToolStatus
        {
            Id = "vsbuildtools",
            Name = "Visual Studio Build Tools",
            Category = "sdk",
            Description = "MSVC compiler (cl.exe), linker & Windows SDK for Rust/CGo (VCTools + Recommended)",
            CommandHint = spec2026.CommandHint,
            InPath = true,
            DefaultVariant = "2026",
        };

        List<VsWhereInfo> detected = [];
        var progX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)";
        var vswhere = Path.Combine(progX86, "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (File.Exists(vswhere))
        {
            detected = await RunVsWhereJsonAsync(vswhere, ct).ConfigureAwait(false);
        }

        var v2026 = BuildVsVariantStatus(spec2026, MatchVsWhereForVariant(detected, "2026"));
        var v2022 = BuildVsVariantStatus(spec2022, MatchVsWhereForVariant(detected, "2022"));
        st.Variants = [v2026, v2022];

        // Default to whichever is installed (preferring 2026 if both exist), otherwise 2026 (newest stable).
        var active = v2026.Installed ? v2026 : (v2022.Installed ? v2022 : v2026);
        st.DefaultVariant = active.Key;
        st.Installed = active.Installed;
        st.Location = active.Location;
        st.RawVersion = active.RawVersion;
        st.Version = active.Version;
        st.CommandHint = active.CommandHint;

        return st;
    }

    private static ToolVariantStatus BuildVsVariantStatus(VsBuildToolsSpec spec, VsWhereInfo? info)
    {
        var variant = new ToolVariantStatus
        {
            Key = spec.Variant,
            Label = spec.Label,
            CommandHint = spec.CommandHint,
        };

        if (info is not null)
        {
            variant.Installed = true;
            variant.Location = info.InstallationPath;
            variant.RawVersion = NormalizeToolVersion(info.InstallationVersion);
            variant.Version = (!string.IsNullOrEmpty(info.CatalogDisplayVersion) && !string.IsNullOrEmpty(info.InstallationVersion))
                ? $"{info.CatalogDisplayVersion} ({info.InstallationVersion})"
                : (!string.IsNullOrEmpty(info.InstallationVersion) ? info.InstallationVersion : info.DisplayName);
        }

        return variant;
    }

    public static List<VsWhereInfo> ParseVsWhereJson(string? json)
    {
        var results = new List<VsWhereInfo>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return results;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return results;
            }
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var disp = item.TryGetProperty("displayName", out var dp) ? dp.GetString() ?? string.Empty : string.Empty;
                var prodId = item.TryGetProperty("productId", out var pidp) ? pidp.GetString() ?? string.Empty : string.Empty;
                var instPath = item.TryGetProperty("installationPath", out var ip) ? ip.GetString() ?? string.Empty : string.Empty;
                var instVer = item.TryGetProperty("installationVersion", out var ivp) ? ivp.GetString() ?? string.Empty : string.Empty;
                var catVer = string.Empty;
                if (item.TryGetProperty("catalog", out var cat) &&
                    cat.TryGetProperty("productDisplayVersion", out var pdv))
                {
                    catVer = pdv.GetString() ?? string.Empty;
                }
                if (!string.IsNullOrWhiteSpace(disp) || !string.IsNullOrWhiteSpace(instPath))
                {
                    results.Add(new VsWhereInfo(disp, prodId, instPath, instVer, catVer));
                }
            }
        }
        catch
        {
            // Ignore malformed JSON.
        }

        return results;
    }

    public static VsWhereInfo? MatchVsWhereForVariant(IReadOnlyList<VsWhereInfo> entries, string variant)
    {
        if (entries.Count == 0)
        {
            return null;
        }

        var spec = ResolveVsBuildToolsSpec(variant);
        var matching = entries.Where(e =>
            e.InstallationVersion.StartsWith(spec.MajorPrefix, StringComparison.OrdinalIgnoreCase) ||
            e.DisplayName.Contains(spec.Variant, StringComparison.OrdinalIgnoreCase) ||
            e.InstallationPath.Contains($@"\{spec.Variant}\", StringComparison.OrdinalIgnoreCase) ||
            (spec.Variant == "2026" && e.InstallationPath.Contains(@"\18\", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (matching.Count == 0)
        {
            return null;
        }

        return matching.FirstOrDefault(e =>
                   e.ProductId.Contains("BuildTools", StringComparison.OrdinalIgnoreCase) ||
                   e.DisplayName.Contains("Build Tools", StringComparison.OrdinalIgnoreCase))
               ?? matching[0];
    }

    private static async Task<List<VsWhereInfo>> RunVsWhereJsonAsync(string vswherePath, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            var (exitCode, stdout, _) = await RunProcessCaptureAsync(
                vswherePath,
                ["-all", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-format", "json", "-utf8"],
                null,
                timeoutCts.Token).ConfigureAwait(false);

            if (exitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                return [];
            }

            return ParseVsWhereJson(stdout);
        }
        catch
        {
            // Ignore vswhere errors.
            return [];
        }
    }

    private static ToolStatus DetectWebView2()
    {
        var st = new ToolStatus
        {
            Id = "webview2",
            Name = "Microsoft Edge WebView2 Runtime",
            Category = "sdk",
            Description = "Evergreen WebView2 runtime required by Wails & Tauri apps",
            CommandHint = "winget install Microsoft.EdgeWebView2Runtime",
            InPath = true,
        };

        (RegistryKey Root, string Subkey)[] locations =
        [
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"),
            (Registry.CurrentUser, @"Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"),
        ];

        foreach (var (root, subkey) in locations)
        {
            try
            {
                using var k = root.OpenSubKey(subkey, writable: false);
                var pv = k?.GetValue("pv") as string;
                if (!string.IsNullOrWhiteSpace(pv))
                {
                    st.Installed = true;
                    st.Version = pv.Trim();
                    st.RawVersion = NormalizeToolVersion(pv);
                    st.Location = "Windows Registry (Evergreen)";
                    return st;
                }
            }
            catch
            {
                // Continue checking next registry hive.
            }
        }

        return st;
    }

    private static async Task<ToolStatus> DetectScoopAsync(CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "scoop",
            Name = "Scoop",
            Category = "pkgmgr",
            Description = "User-space Windows CLI package & bucket installer (no Admin needed)",
            CommandHint = "irm get.scoop.sh | iex",
            Requires = "PowerShell + Git",
        };
        var exe = FindScoopCmd();
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            var rawOut = await RunFullOutputCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            var ver = ParseScoopVersion(rawOut);
            if (!string.IsNullOrEmpty(ver))
            {
                st.Version = "v" + ver;
                st.RawVersion = ver;
            }
            else
            {
                st.Version = "Installed";
            }
        }
        return st;
    }

    private static async Task<ToolStatus> DetectChocoAsync(CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "choco",
            Name = "Chocolatey",
            Category = "pkgmgr",
            Description = "Classic Windows software automation & CLI package manager",
            CommandHint = "choco upgrade chocolatey -y",
            Requires = "Admin (UAC)",
        };
        var exe = FindChocoExe();
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectNpmAsync(string baseDir, CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "npm",
            Name = "npm",
            Category = "pkgmgr",
            Description = "Node.js global package manager (bundled with Node.js)",
            CommandHint = "npm install -g npm@latest",
            Requires = "Node.js",
        };
        var exe = FindNpmCmd(baseDir);
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectPnpmAsync(string baseDir, CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "pnpm",
            Name = "pnpm",
            Category = "pkgmgr",
            Description = "Fast, disk-space efficient Node.js package manager",
            CommandHint = "npm install -g pnpm@latest",
            Requires = "Node.js (or Standalone)",
        };
        var exe = FindPnpmBin(baseDir);
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectBunAsync(CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "bun",
            Name = "Bun",
            Category = "pkgmgr",
            Description = "All-in-one ultra-fast JavaScript package manager & runtime",
            CommandHint = "bun.exe (GitHub official windows-x64 release)",
        };
        var exe = FindBunExe();
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectUvAsync(CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "uv",
            Name = "uv (Astral)",
            Category = "pkgmgr",
            Description = "Ultra-fast Python package, pipx & venv manager written in Rust",
            CommandHint = "uv.exe (GitHub official windows-msvc release)",
        };
        var exe = FindUvExe();
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectPipAsync(string baseDir, CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "pip",
            Name = "pip (Python)",
            Category = "pkgmgr",
            Description = "Standard Python package installer from PyPI (bundled with Python)",
            CommandHint = "python -m pip install --upgrade pip",
            Requires = "Python",
        };
        var exe = FindPipExe(baseDir);
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectCargoAsync(string baseDir, CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "cargo",
            Name = "Cargo (Rust)",
            Category = "pkgmgr",
            Description = "Rust package & CLI binary manager from crates.io (bundled with Rust)",
            CommandHint = "cargo install <crate>",
            Requires = "Rust Toolchain",
        };
        var exe = FindCargoExe(baseDir);
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectDotnetAsync(string baseDir, CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "dotnet",
            Name = ".NET Tool",
            Category = "pkgmgr",
            Description = "NuGet global CLI tools manager built into the .NET SDK",
            CommandHint = "dotnet tool install -g <tool>",
            Requires = ".NET SDK",
        };
        var exe = FindDotnetExe(baseDir);
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    private static async Task<ToolStatus> DetectPSGalleryAsync(CancellationToken ct)
    {
        var st = new ToolStatus
        {
            Id = "psgallery",
            Name = "PSGallery (PS7)",
            Category = "pkgmgr",
            Description = "PowerShell Gallery module & script manager powered by PowerShell 7",
            CommandHint = "Install-PSResource / Install-Module",
            Requires = "PowerShell 7",
        };
        var exe = FindPwshExe();
        if (!string.IsNullOrEmpty(exe))
        {
            st.Installed = true;
            st.Location = exe;
            st.BinDir = Path.GetDirectoryName(exe) ?? string.Empty;
            st.InPath = PathContainsDir(PathManagerService.EffectiveProcessPath(), st.BinDir);
            st.Version = await RunVersionCmdAsync(exe, ["--version"], ct).ConfigureAwait(false);
            st.RawVersion = NormalizeToolVersion(st.Version);
        }
        return st;
    }

    // --- Upstream Latest Fetchers ---

    private static async Task<string> FetchGoProxyLatestAsync(string url, CancellationToken ct)
    {
        using var doc = await FetchJsonDocAsync(url, ct).ConfigureAwait(false);
        return doc.RootElement.TryGetProperty("Version", out var p) ? p.GetString() ?? string.Empty : string.Empty;
    }

    private static async Task<string> FetchCratesTauriLatestAsync(CancellationToken ct)
    {
        using var doc = await FetchJsonDocAsync("https://crates.io/api/v1/crates/tauri-cli", ct).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("crate", out var crate))
        {
            return string.Empty;
        }
        var maxStable = crate.TryGetProperty("max_stable_version", out var msv) ? msv.GetString() ?? string.Empty : string.Empty;
        if (!string.IsNullOrEmpty(maxStable))
        {
            return maxStable;
        }
        return crate.TryGetProperty("max_version", out var mv) ? mv.GetString() ?? string.Empty : string.Empty;
    }

    private static async Task<string> FetchVSBuildToolsLatestAsync(string channelUrl, CancellationToken ct)
    {
        using var doc = await FetchJsonDocAsync(channelUrl, ct).ConfigureAwait(false);
        if (doc.RootElement.TryGetProperty("channelItems", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                var id = item.TryGetProperty("id", out var idp) ? idp.GetString() : null;
                var ver = item.TryGetProperty("version", out var vp) ? vp.GetString() : null;
                if (id == "Microsoft.VisualStudio.Product.BuildTools" && !string.IsNullOrEmpty(ver))
                {
                    return ver;
                }
            }
        }
        throw new InvalidOperationException("BuildTools channel item not found.");
    }

    private static async Task<string> FetchWebView2LatestAsync(CancellationToken ct)
    {
        var (ver, _, _) = await ResolveWingetPackageShowAsync(WebView2WingetId, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(ver))
        {
            return ver;
        }

        using var doc = await FetchJsonDocAsync("https://edgeupdates.microsoft.com/api/products?view=enterprise", ct).ConfigureAwait(false);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var prod in doc.RootElement.EnumerateArray())
            {
                var pName = prod.TryGetProperty("Product", out var pp) ? pp.GetString() : null;
                if (pName != "Stable" || !prod.TryGetProperty("Releases", out var rels) || rels.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                foreach (var rel in rels.EnumerateArray())
                {
                    var plat = rel.TryGetProperty("Platform", out var plp) ? plp.GetString() : null;
                    var arch = rel.TryGetProperty("Architecture", out var ap) ? ap.GetString() : null;
                    var pv = rel.TryGetProperty("ProductVersion", out var pvp) ? pvp.GetString() : null;
                    if (plat == "Windows" && arch == "x64" && !string.IsNullOrEmpty(pv))
                    {
                        return pv;
                    }
                }
            }
        }
        throw new InvalidOperationException("WebView2 Stable Windows x64 release not found.");
    }

    private static async Task<string> FetchGitHubLatestTagAsync(string apiUrl, CancellationToken ct)
    {
        using var doc = await FetchJsonDocAsync(apiUrl, ct).ConfigureAwait(false);
        var tag = doc.RootElement.TryGetProperty("tag_name", out var tp) ? tp.GetString() ?? string.Empty : string.Empty;
        if (string.IsNullOrWhiteSpace(tag))
        {
            throw new InvalidOperationException("empty tag_name");
        }
        return tag;
    }

    private static async Task<string> FetchNpmRegistryLatestAsync(string apiUrl, CancellationToken ct)
    {
        using var doc = await FetchJsonDocAsync(apiUrl, ct).ConfigureAwait(false);
        var ver = doc.RootElement.TryGetProperty("version", out var vp) ? vp.GetString() ?? string.Empty : string.Empty;
        if (string.IsNullOrWhiteSpace(ver))
        {
            throw new InvalidOperationException("empty version");
        }
        return ver;
    }

    private static async Task<string> FetchPypiPipLatestAsync(CancellationToken ct)
    {
        using var doc = await FetchJsonDocAsync("https://pypi.org/pypi/pip/json", ct).ConfigureAwait(false);
        if (doc.RootElement.TryGetProperty("info", out var info) &&
            info.TryGetProperty("version", out var vp))
        {
            return vp.GetString() ?? string.Empty;
        }
        return string.Empty;
    }

    private static async Task<JsonDocument> FetchJsonDocAsync(string url, CancellationToken ct)
    {
        using var resp = await ToolHttpClient.GetAsync(url, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
        }
        var data = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonDocument.Parse(data);
    }

    // --- Install / Update / Fix Implementations ---

    private static async Task InstallGoToolAsync(
        string baseDir,
        string mode,
        string pkgSpec,
        string binName,
        BiLogger? log,
        CancellationToken ct)
    {
        var goExe = FindExecutableWithFallback(baseDir, "go", "bin", "go.exe");
        if (string.IsNullOrEmpty(goExe))
        {
            throw new InvalidOperationException($"go.exe not found in PATH or {Path.Combine(baseDir, "go")}; install & activate Go first.");
        }

        string[] args = mode == "fix" ? ["install", "-a", pkgSpec] : ["install", pkgSpec];
        var cmdLine = $"{goExe} {string.Join(' ', args)}";
        log?.Invoke("CMD", cmdLine, cmdLine);

        var envPath = BuildMergedEnvPath(baseDir);
        await RunStreamingCommandAsync(goExe, args, envPath, log, ct).ConfigureAwait(false);

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var goBinDir = Path.Combine(home, "go", "bin");
        var installedExe = Path.Combine(goBinDir, binName);
        log?.Invoke("OK", $"Installed at: {installedExe}", $"Berhasil diinstal di: {installedExe}");

        if (!PathContainsDir(PathManagerService.EffectiveProcessPath(), goBinDir))
        {
            var shortName = binName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? binName[..^4] : binName;
            log?.Invoke("WARN",
                $"{goBinDir} is not in PATH yet. Click Add to PATH if terminal cannot find '{shortName}'.",
                $"{goBinDir} belum ada di PATH. Klik tombol Add to PATH jika terminal belum mengenali '{shortName}'.");
        }
    }

    public static string CargoBinDir()
    {
        var cargoHome = Environment.GetEnvironmentVariable("CARGO_HOME");
        if (!string.IsNullOrWhiteSpace(cargoHome))
        {
            return Path.Combine(cargoHome.Trim(), "bin");
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".cargo", "bin");
    }

    public static string FindCargoBinstallExe(string baseDir)
    {
        var inPath = FindInEffectivePath("cargo-binstall.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;
        var inCargoBin = Path.Combine(CargoBinDir(), "cargo-binstall.exe");
        if (File.Exists(inCargoBin)) return inCargoBin;
        return FindExecutableWithFallback(baseDir, "rust", "bin", "cargo-binstall.exe");
    }

    public static IReadOnlyList<string> BuildCargoBinstallArgs(string crateId, string mode)
    {
        var normMode = (mode ?? "install").Trim().ToLowerInvariant();
        var args = new List<string> { "--no-confirm", "--disable-strategies", "compile" };
        if (normMode is "update" or "fix")
        {
            args.Add("--force");
        }
        args.Add(crateId.Trim());
        return args;
    }

    public static IReadOnlyList<string> BuildCargoInstallArgs(
        string crateId,
        string mode,
        int buildJobs = 0,
        bool forceOnUpdate = false)
    {
        var normMode = (mode ?? "install").Trim().ToLowerInvariant();
        var args = new List<string> { "install", crateId.Trim() };
        var clampedJobs = buildJobs <= 0 ? 0 : Math.Clamp(buildJobs, 1, 64);
        if (clampedJobs > 0)
        {
            args.Add("--jobs");
            args.Add(clampedJobs.ToString(CultureInfo.InvariantCulture));
        }
        if (normMode == "fix" || (forceOnUpdate && normMode == "update"))
        {
            args.Add("--force");
        }
        return args;
    }

    public static async Task InstallCargoBinstallAsync(
        string baseDir,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct = default)
    {
        var isArm64 = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        var url = isArm64 ? CargoBinstallWinArm64ZipUrl : CargoBinstallWinX64ZipUrl;
        var fileName = isArm64
            ? "cargo-binstall-aarch64-pc-windows-msvc.zip"
            : "cargo-binstall-x86_64-pc-windows-msvc.zip";

        var cacheDir = Path.Combine(baseDir, "_cache");
        log?.Invoke("INFO",
            "Downloading official cargo-binstall Windows prebuilt archive from GitHub...",
            "Mengunduh arsip prebuilt resmi cargo-binstall Windows dari GitHub...");

        var zipPath = await ArchiveService.DownloadFileNamedAsync(
            url,
            cacheDir,
            fileName,
            WrapToolProgress(onProgress, "cargo-binstall"),
            log,
            ct).ConfigureAwait(false);

        var targetDir = CargoBinDir();
        Directory.CreateDirectory(targetDir);
        ArchiveService.ExtractNamedExesFromZip(
            zipPath,
            targetDir,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cargo-binstall.exe" });

        var exePath = Path.Combine(targetDir, "cargo-binstall.exe");
        log?.Invoke("OK",
            $"cargo-binstall installed at: {exePath}",
            $"cargo-binstall selesai dipasang di: {exePath}");
    }

    public static async Task RunCargoInstallAsync(
        string cargoExe,
        string crateId,
        string mode,
        string baseDir,
        CargoExecutionOptions? cargoOptions,
        BiLogger? log,
        CancellationToken ct,
        bool forceOnUpdate = false)
    {
        var opts = cargoOptions ?? CargoExecutionOptions.Default;
        var envPath = BuildMergedEnvPath(baseDir);
        var priority = opts.LowPriority ? ProcessPriorityClass.BelowNormal : (ProcessPriorityClass?)null;
        Dictionary<string, string>? extraEnv = opts.BuildJobs > 0
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["CARGO_BUILD_JOBS"] = Math.Clamp(opts.BuildJobs, 1, 64).ToString(CultureInfo.InvariantCulture),
            }
            : null;

        if (opts.PreferBinstall)
        {
            var binstallExe = FindCargoBinstallExe(baseDir);
            if (!string.IsNullOrEmpty(binstallExe))
            {
                var binstallArgs = BuildCargoBinstallArgs(crateId, mode);
                var binstallCmd = $"{binstallExe} {string.Join(' ', binstallArgs)}";
                log?.Invoke("INFO",
                    $"cargo-binstall detected — downloading prebuilt binary for {crateId}...",
                    $"cargo-binstall terdeteksi — mencoba unduh binary siap pakai untuk {crateId}...");
                log?.Invoke("CMD", binstallCmd, binstallCmd);

                try
                {
                    await RunStreamingCommandAsync(binstallExe, binstallArgs, envPath, log, ct, priority, extraEnv).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log?.Invoke("WARN",
                        $"Prebuilt binary via cargo-binstall unavailable ({ex.Message}); falling back to source compilation with cargo install...",
                        $"Binary siap pakai via cargo-binstall tidak tersedia ({ex.Message}); beralih ke kompilasi source dengan cargo install...");
                }
            }
        }

        var installArgs = BuildCargoInstallArgs(crateId, mode, opts.BuildJobs, forceOnUpdate);
        var argStr = string.Join(' ', installArgs);
        var perfHints = new List<string>(2);
        if (opts.BuildJobs > 0)
        {
            perfHints.Add($"jobs={Math.Clamp(opts.BuildJobs, 1, 64)}");
        }
        if (opts.LowPriority)
        {
            perfHints.Add("BelowNormal CPU");
        }
        var hintSuffixEn = perfHints.Count > 0 ? $" [{string.Join(", ", perfHints)}]" : string.Empty;
        log?.Invoke("CMD",
            $"{cargoExe} {argStr}{hintSuffixEn} (compiling crates may take several minutes)",
            $"{cargoExe} {argStr}{hintSuffixEn} (proses kompilasi mungkin memakan waktu beberapa menit)");

        await RunStreamingCommandAsync(cargoExe, installArgs, envPath, log, ct, priority, extraEnv).ConfigureAwait(false);
    }

    private static async Task InstallCargoTauriAsync(
        string baseDir,
        string mode,
        CargoExecutionOptions? cargoOptions,
        BiLogger? log,
        CancellationToken ct)
    {
        var cargoExe = FindCargoExe(baseDir);
        if (string.IsNullOrEmpty(cargoExe))
        {
            throw new InvalidOperationException($"cargo.exe not found in PATH or {Path.Combine(baseDir, "rust")}; install & activate Rust first.");
        }

        await RunCargoInstallAsync(cargoExe, "tauri-cli", mode, baseDir, cargoOptions, log, ct, forceOnUpdate: true).ConfigureAwait(false);

        var installedExe = Path.Combine(CargoBinDir(), "cargo-tauri.exe");
        log?.Invoke("OK", $"Tauri CLI installed at: {installedExe}", $"Tauri CLI selesai diinstal di: {installedExe}");
    }

    private static async Task InstallVSBuildToolsAsync(
        string baseDir,
        string mode,
        string? variant,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct)
    {
        var spec = ResolveVsBuildToolsSpec(variant);
        var overrideArgs = spec.OverrideArgs;
        var wingetExe = FindWingetExe();
        if (!string.IsNullOrEmpty(wingetExe))
        {
            var subCmd = mode == "update" ? "upgrade" : "install";
            var args = new List<string> { subCmd, "--id", spec.WingetId, "-e" };
            if (mode == "fix")
            {
                args.Add("--force");
            }
            args.AddRange(["--accept-source-agreements", "--accept-package-agreements", "--override", overrideArgs]);

            log?.Invoke("CMD",
                $"winget {subCmd} {spec.WingetId} (VCTools + Recommended)...",
                $"winget {subCmd} {spec.WingetId} (VCTools + Rekomendasi)...");
            try
            {
                await RunStreamingCommandAsync(wingetExe, args, BuildMergedEnvPath(baseDir), log, ct).ConfigureAwait(false);
                log?.Invoke("OK", $"{spec.DisplayName} completed.", $"{spec.DisplayName} selesai diproses.");
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log?.Invoke("WARN",
                    $"winget {subCmd} failed ({ex.Message}), downloading official Microsoft installer...",
                    $"winget {subCmd} gagal ({ex.Message}), mengunduh installer resmi Microsoft...");
            }
        }

        log?.Invoke("INFO",
            $"Downloading {spec.BootstrapFileName} ({spec.DisplayName}) from Microsoft...",
            $"Mengunduh {spec.BootstrapFileName} ({spec.DisplayName}) dari Microsoft...");
        var cacheDir = Path.Combine(baseDir, "_cache");
        var installer = await ArchiveService.DownloadFileNamedAsync(
            spec.BootstrapUrl,
            cacheDir,
            spec.BootstrapFileName,
            WrapToolProgress(onProgress, spec.DisplayName),
            log,
            ct).ConfigureAwait(false);

        string[] bootArgs = mode switch
        {
            "fix" => ["--repair", "--wait", "--passive"],
            "update" => ["--update", "--wait", "--passive"],
            _ => ["--wait", "--passive", "--add", "Microsoft.VisualStudio.Workload.VCTools", "--includeRecommended"],
        };

        onProgress?.Invoke(new ProgressEvent("install", -1, Detail: $"{spec.DisplayName}..."));
        var bootStr = string.Join(' ', bootArgs);
        log?.Invoke("CMD", $"Running {installer} {bootStr}", $"Menjalankan {installer} {bootStr}");

        try
        {
            await RunInstallerWithElevationFallbackAsync(installer, bootArgs, BuildMergedEnvPath(baseDir), log, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsExitCode(ex, 3010))
        {
            log?.Invoke("OK",
                $"{spec.DisplayName} completed; restart Windows to finish applying updates.",
                $"{spec.DisplayName} selesai; restart Windows untuk menyelesaikan pembaruan.");
        }
    }

    private static async Task InstallWebView2Async(
        string baseDir,
        string mode,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct)
    {
        var (showVer, showUrl, _) = await ResolveWingetPackageShowAsync(WebView2WingetId, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(showVer))
        {
            var cleanVer = NormalizeToolVersion(showVer);
            if (!string.IsNullOrEmpty(cleanVer))
            {
                ToolLatestCache["webview2"] = cleanVer;
            }
            if (mode == "update")
            {
                var cur = DetectWebView2();
                if (cur.Installed && !string.IsNullOrEmpty(cur.RawVersion) && !string.IsNullOrEmpty(cleanVer) &&
                    PathManagerService.CompareSemver(cur.RawVersion, cleanVer) >= 0)
                {
                    log?.Invoke("OK",
                        $"WebView2 Runtime v{cur.RawVersion} is already up to date (latest Winget Evergreen: v{cleanVer}).",
                        $"WebView2 Runtime v{cur.RawVersion} sudah versi terbaru (Winget Evergreen terbaru: v{cleanVer}).");
                    return;
                }
            }
        }

        var wingetExe = FindWingetExe();
        if (!string.IsNullOrEmpty(wingetExe))
        {
            var subCmd = mode == "update" ? "upgrade" : "install";
            var args = new List<string> { subCmd, "--id", WebView2WingetId, "-e" };
            if (mode == "fix")
            {
                args.Add("--force");
            }
            args.AddRange(["--silent", "--accept-source-agreements", "--accept-package-agreements"]);

            log?.Invoke("CMD", $"winget {subCmd} {WebView2WingetId}...", $"winget {subCmd} {WebView2WingetId}...");
            try
            {
                await RunStreamingCommandAsync(wingetExe, args, BuildMergedEnvPath(baseDir), log, ct).ConfigureAwait(false);
                log?.Invoke("OK", "WebView2 Runtime completed.", "WebView2 Runtime selesai diproses.");
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log?.Invoke("WARN",
                    $"winget {subCmd} failed ({ex.Message}), downloading official WebView2 installer...",
                    $"winget {subCmd} gagal ({ex.Message}), mengunduh installer resmi WebView2...");
            }
        }

        var cacheDir = Path.Combine(baseDir, "_cache");
        var dlUrl = WebView2BootstrapUrl;
        var dlFile = "MicrosoftEdgeWebview2Setup.exe";
        var dlMsgEn = "Downloading official MicrosoftEdgeWebview2Setup.exe (~1.8 MB bootstrapper)...";
        var dlMsgId = "Mengunduh installer resmi MicrosoftEdgeWebview2Setup.exe (~1.8 MB bootstrapper)...";

        if (!string.IsNullOrEmpty(showUrl) && (mode is "update" or "fix" || DetectWebView2().Installed))
        {
            dlUrl = showUrl;
            dlFile = "MicrosoftEdgeWebView2RuntimeInstallerX64.exe";
            dlMsgEn = "Downloading official standalone WebView2 Runtime x64 installer...";
            dlMsgId = "Mengunduh installer standalone resmi WebView2 Runtime x64...";
        }

        log?.Invoke("INFO", dlMsgEn, dlMsgId);
        var installer = await ArchiveService.DownloadFileNamedAsync(
            dlUrl,
            cacheDir,
            dlFile,
            WrapToolProgress(onProgress, "WebView2"),
            log,
            ct).ConfigureAwait(false);

        onProgress?.Invoke(new ProgressEvent("install", -1, Detail: "Installing WebView2 Runtime..."));
        log?.Invoke("CMD", $"Running {installer} /silent /install", $"Menjalankan {installer} /silent /install");

        try
        {
            await RunInstallerWithElevationFallbackAsync(installer, ["/silent", "/install"], BuildMergedEnvPath(baseDir), log, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsExitCode(ex, 3010))
        {
            log?.Invoke("OK",
                "WebView2 update staged; restart UniDevUI or Windows to finish applying the new runtime version.",
                "Pembaruan WebView2 sudah disiapkan; restart UniDevUI atau Windows untuk menyelesaikan aktivasi versi baru.");
        }
        catch (Exception ex) when (IsExitCode(ex, 0x80040828, -2147219416))
        {
            var cur = DetectWebView2();
            if (cur.Installed && mode != "fix")
            {
                log?.Invoke("OK",
                    $"WebView2 Runtime (v{cur.RawVersion}) is already installed on this machine (EdgeUpdate returned 0x80040828).",
                    $"WebView2 Runtime (v{cur.RawVersion}) sudah terpasang di sistem (EdgeUpdate kode 0x80040828).");
                return;
            }
            throw new InvalidOperationException(
                "EdgeUpdate reported WebView2 Runtime is already installed (0x80040828); repair via Windows Settings -> Installed Apps -> Microsoft Edge WebView2 Runtime -> Modify",
                ex);
        }
    }

    private static async Task InstallScoopAsync(string baseDir, string mode, BiLogger? log, CancellationToken ct)
    {
        var envPath = BuildMergedEnvPath(baseDir);
        var scoopCmd = FindScoopCmd();
        if (!string.IsNullOrEmpty(scoopCmd) && mode == "update")
        {
            log?.Invoke("CMD", $"{scoopCmd} update", $"{scoopCmd} update");
            await RunStreamingCommandAsync(scoopCmd, ["update"], envPath, log, ct).ConfigureAwait(false);
            return;
        }

        var psScript = IsProcessElevated()
            ? $"$ProgressPreference = 'SilentlyContinue'; & ([scriptblock]::Create((Invoke-RestMethod -Uri '{ScoopInstallUrl}'))) -RunAsAdmin"
            : $"$ProgressPreference = 'SilentlyContinue'; Invoke-RestMethod -Uri '{ScoopInstallUrl}' | Invoke-Expression";

        log?.Invoke("CMD",
            "powershell -NoProfile -ExecutionPolicy Bypass (irm https://get.scoop.sh | iex)",
            "powershell -NoProfile -ExecutionPolicy Bypass (irm https://get.scoop.sh | iex)");
        await RunEncodedPowerShellAsync(psScript, envPath, elevate: false, log, ct).ConfigureAwait(false);
        log?.Invoke("OK", "Scoop installed successfully.", "Scoop berhasil diinstal.");
    }

    private static async Task InstallChocolateyAsync(string baseDir, string mode, BiLogger? log, CancellationToken ct)
    {
        var envPath = BuildMergedEnvPath(baseDir);
        var chocoExe = FindChocoExe();
        if (!string.IsNullOrEmpty(chocoExe) && mode == "update")
        {
            log?.Invoke("CMD", $"{chocoExe} upgrade chocolatey -y --no-progress", $"{chocoExe} upgrade chocolatey -y --no-progress");
            await RunInstallerWithElevationFallbackAsync(chocoExe, ["upgrade", "chocolatey", "-y", "--no-progress"], envPath, log, ct).ConfigureAwait(false);
            return;
        }

        var psScript =
            $"Set-ExecutionPolicy Bypass -Scope Process -Force; [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.ServicePointManager]::SecurityProtocol -bor 3072; iex ((New-Object System.Net.WebClient).DownloadString('{ChocoInstallUrl}'))";
        var elevate = !IsProcessElevated();
        if (elevate)
        {
            log?.Invoke("WARN",
                "Chocolatey installation requires Administrator elevation, launching UAC prompt...",
                "Instalasi Chocolatey membutuhkan hak Administrator, menampilkan prompt UAC...");
        }
        else
        {
            log?.Invoke("CMD",
                "Installing Chocolatey via official install.ps1...",
                "Menginstal Chocolatey melalui install.ps1 resmi...");
        }

        await RunEncodedPowerShellAsync(psScript, envPath, elevate, log, ct).ConfigureAwait(false);
        log?.Invoke("OK", "Chocolatey installation completed.", "Instalasi Chocolatey selesai.");
    }

    private static async Task InstallNpmCliAsync(string baseDir, string mode, BiLogger? log, CancellationToken ct)
    {
        var npmCmd = FindNpmCmd(baseDir);
        if (string.IsNullOrEmpty(npmCmd))
        {
            throw new InvalidOperationException("npm.cmd not found; download & activate Node.js in Core Runtimes first.");
        }
        string[] args = mode == "fix" ? ["install", "-g", "npm@latest", "--force"] : ["install", "-g", "npm@latest"];
        var cmdLine = $"{npmCmd} {string.Join(' ', args)}";
        log?.Invoke("CMD", cmdLine, cmdLine);
        await RunStreamingCommandAsync(npmCmd, args, BuildMergedEnvPath(baseDir), log, ct).ConfigureAwait(false);
        log?.Invoke("OK", "npm updated to latest release.", "npm selesai diperbarui ke rilis terbaru.");
    }

    private static async Task InstallPnpmCliAsync(
        string baseDir,
        string mode,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct)
    {
        var npmCmd = FindNpmCmd(baseDir);
        if (!string.IsNullOrEmpty(npmCmd) && mode != "fix")
        {
            log?.Invoke("CMD", $"{npmCmd} install -g pnpm@latest", $"{npmCmd} install -g pnpm@latest");
            try
            {
                await RunStreamingCommandAsync(npmCmd, ["install", "-g", "pnpm@latest"], BuildMergedEnvPath(baseDir), log, ct).ConfigureAwait(false);
                log?.Invoke("OK", "pnpm installed/updated via npm.", "pnpm selesai dipasang/diperbarui lewat npm.");
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                log?.Invoke("WARN",
                    "npm global install failed, trying standalone pnpm-win-x64.exe binary...",
                    "Install global via npm gagal, mencoba binary standalone pnpm-win-x64.exe...");
            }
        }

        var targetDir = PnpmInstallDir();
        Directory.CreateDirectory(targetDir);
        var cacheDir = Path.Combine(baseDir, "_cache");
        var downloaded = await ArchiveService.DownloadFileNamedAsync(
            PnpmWinExeUrl,
            cacheDir,
            "pnpm-win-x64.exe",
            WrapToolProgress(onProgress, "pnpm"),
            log,
            ct).ConfigureAwait(false);

        var destExe = Path.Combine(targetDir, "pnpm.exe");
        var tmpPath = destExe + ".tmp";
        File.Copy(downloaded, tmpPath, overwrite: true);
        File.Move(tmpPath, destExe, overwrite: true);
        log?.Invoke("OK", $"pnpm standalone installed at: {destExe}", $"pnpm standalone selesai dipasang di: {destExe}");
    }

    private static async Task InstallBunCliAsync(
        string baseDir,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct)
    {
        var cacheDir = Path.Combine(baseDir, "_cache");
        log?.Invoke("INFO",
            "Downloading official Bun Windows x64 archive from GitHub...",
            "Mengunduh arsip resmi Bun Windows x64 dari GitHub...");
        var zipPath = await ArchiveService.DownloadFileNamedAsync(
            BunWinZipUrl,
            cacheDir,
            "bun-windows-x64.zip",
            WrapToolProgress(onProgress, "Bun"),
            log,
            ct).ConfigureAwait(false);

        var targetDir = BunInstallDir();
        ArchiveService.ExtractNamedExesFromZip(zipPath, targetDir, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "bun.exe" });
        var exePath = Path.Combine(targetDir, "bun.exe");
        log?.Invoke("OK", $"Bun installed at: {exePath}", $"Bun selesai dipasang di: {exePath}");
    }

    private static async Task InstallUvCliAsync(
        string baseDir,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct)
    {
        var cacheDir = Path.Combine(baseDir, "_cache");
        log?.Invoke("INFO",
            "Downloading official uv Windows x64 archive from GitHub (Astral)...",
            "Mengunduh arsip resmi uv Windows x64 dari GitHub (Astral)...");
        var zipPath = await ArchiveService.DownloadFileNamedAsync(
            UvWinZipUrl,
            cacheDir,
            "uv-x86_64-pc-windows-msvc.zip",
            WrapToolProgress(onProgress, "uv"),
            log,
            ct).ConfigureAwait(false);

        var targetDir = UvInstallDir();
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "uv.exe", "uvx.exe", "uvw.exe" };
        ArchiveService.ExtractNamedExesFromZip(zipPath, targetDir, wanted);
        var exePath = Path.Combine(targetDir, "uv.exe");
        log?.Invoke("OK", $"uv installed at: {exePath}", $"uv selesai dipasang di: {exePath}");
    }

    private static async Task InstallPipCliAsync(string baseDir, string mode, BiLogger? log, CancellationToken ct)
    {
        var pyExe = FindPythonExe(baseDir);
        var pipExe = FindPipExe(baseDir);
        var envPath = BuildMergedEnvPath(baseDir);

        if (!string.IsNullOrEmpty(pipExe) && (mode == "update" || string.IsNullOrEmpty(pyExe)))
        {
            var args = new List<string> { "install", "--upgrade", "pip" };
            if (mode == "fix")
            {
                args.Add("--force-reinstall");
            }
            var cmdLine = $"{pipExe} {string.Join(' ', args)}";
            log?.Invoke("CMD", cmdLine, cmdLine);
            await RunStreamingCommandAsync(pipExe, args, envPath, log, ct).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrEmpty(pyExe))
        {
            throw new InvalidOperationException("python.exe not found; download & activate Python in Core Runtimes first.");
        }

        log?.Invoke("CMD", $"{pyExe} -m ensurepip --upgrade", $"{pyExe} -m ensurepip --upgrade");
        await RunStreamingCommandAsync(pyExe, ["-m", "ensurepip", "--upgrade"], envPath, log, ct).ConfigureAwait(false);
        await RunStreamingCommandAsync(pyExe, ["-m", "pip", "install", "--upgrade", "pip"], envPath, log, ct).ConfigureAwait(false);

        if (string.IsNullOrEmpty(FindPipExe(baseDir)))
        {
            var pyDir = Path.GetDirectoryName(pyExe);
            if (!string.IsNullOrEmpty(pyDir))
            {
                var pipBat = Path.Combine(pyDir, "pip.bat");
                File.WriteAllText(pipBat, "@echo off\r\n\"%~dp0python.exe\" -m pip %*\r\n", new UTF8Encoding(false));
            }
        }
    }

    private static async Task InstallCargoCliAsync(string baseDir, BiLogger? log, CancellationToken ct)
    {
        var rustup = FindRustupExe(baseDir);
        if (!string.IsNullOrEmpty(rustup))
        {
            log?.Invoke("CMD", $"{rustup} update", $"{rustup} update");
            await RunStreamingCommandAsync(rustup, ["update"], BuildMergedEnvPath(baseDir), log, ct).ConfigureAwait(false);
            return;
        }
        throw new InvalidOperationException("cargo.exe comes with Rust Toolchain; install & activate Rust in Core Runtimes & Dev Stack first.");
    }

    private static void InstallDotnetCli(string baseDir)
    {
        if (!string.IsNullOrEmpty(FindDotnetExe(baseDir)))
        {
            throw new InvalidOperationException(".NET Tool CLI is bundled with .NET SDK; manage SDK versions from Core Runtimes & Dev Stack.");
        }
        throw new InvalidOperationException("dotnet.exe not found; install & activate .NET SDK in Core Runtimes & Dev Stack first.");
    }

    private static async Task InstallPSGalleryCliAsync(string baseDir, string mode, BiLogger? log, CancellationToken ct)
    {
        var wingetExe = FindWingetExe();
        if (string.IsNullOrEmpty(wingetExe))
        {
            throw new InvalidOperationException("winget.exe not found; install PowerShell 7 from Windows Apps or microsoft.com/powershell.");
        }
        var sub = mode == "update" ? "upgrade" : "install";
        string[] args = [sub, "--id", "Microsoft.PowerShell", "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements"];
        var cmdLine = "winget " + string.Join(' ', args);
        log?.Invoke("CMD", cmdLine, cmdLine);
        await RunStreamingCommandAsync(wingetExe, args, BuildMergedEnvPath(baseDir), log, ct).ConfigureAwait(false);
    }

    // --- Process & Elevation Helpers ---

    private static async Task<(string Version, string InstallerUrl, Exception? Error)> ResolveWingetPackageShowAsync(
        string wingetId,
        CancellationToken ct)
    {
        var wingetExe = FindWingetExe();
        if (string.IsNullOrEmpty(wingetExe))
        {
            return (string.Empty, string.Empty, new FileNotFoundException("winget.exe not found"));
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var (exitCode, stdout, stderr) = await RunProcessCaptureAsync(
                wingetExe,
                ["show", "--id", wingetId, "-e", "--source", "winget", "--accept-source-agreements"],
                null,
                timeoutCts.Token).ConfigureAwait(false);

            var (ver, url) = ParseWingetShowVersionAndUrl(stdout + "\n" + stderr);
            if (string.IsNullOrEmpty(ver) && string.IsNullOrEmpty(url) && exitCode != 0)
            {
                return (string.Empty, string.Empty, new InvalidOperationException($"winget show exited with {exitCode}"));
            }
            return (ver, url, null);
        }
        catch (Exception ex)
        {
            return (string.Empty, string.Empty, ex);
        }
    }

    public static async Task RunStreamingCommandAsync(
        string exe,
        IReadOnlyList<string> args,
        string? mergedPath,
        BiLogger? log,
        CancellationToken ct,
        ProcessPriorityClass? priorityClass = null,
        IReadOnlyDictionary<string, string>? extraEnv = null)
    {
        var startInfo = BuildStartInfo(exe, args, mergedPath, redirect: true, extraEnv);
        using var proc = new Process { StartInfo = startInfo };
        try
        {
            if (!proc.Start())
            {
                throw new InvalidOperationException($"Failed to start {Path.GetFileName(exe)}");
            }
            if (priorityClass.HasValue)
            {
                try
                {
                    proc.PriorityClass = priorityClass.Value;
                }
                catch
                {
                    // Best-effort: ignore if process already exited or OS disallows priority change.
                }
            }
        }
        catch (Win32Exception)
        {
            throw;
        }

        var stdoutTask = PumpStreamAsync(proc.StandardOutput, isStderr: false, log, ct);
        var stderrTask = PumpStreamAsync(proc.StandardError, isStderr: true, log, ct);

        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore kill errors.
            }
            throw;
        }

        if (proc.ExitCode != 0)
        {
            throw new ToolExitException(proc.ExitCode, $"Command failed with exit code {proc.ExitCode} (0x{unchecked((uint)proc.ExitCode):X}).");
        }
    }

    /// <summary>
    /// Classifies a line emitted on StandardError so normal CLI progress output
    /// (such as Go module downloads, Cargo compilation, Git cloning, or npm notices)
    /// is logged as neutral STDOUT rather than alarming red ERROR lines.
    /// </summary>
    public static string ClassifyStderrLogLevel(string? rawLine)
    {
        var cleaned = ConPtyRunner.StripAnsi(rawLine).Trim();
        if (string.IsNullOrEmpty(cleaned))
        {
            return "STDOUT";
        }

        var lower = cleaned.ToLowerInvariant();

        // 1. Cek penanda error terlebih dahulu agar pesan seperti "Installing ... failed: access is denied" tidak lolos sebagai STDOUT.
        string[] errorPrefixes =
        [
            "error:",
            "error[",
            "err:",
            "err!",
            "fatal:",
            "fatal error",
            "panic:",
            "npm error",
            "npm err!",
            "pip error",
            "cargo error",
            "go: error",
            "go: cannot ",
            "go: failed ",
            "go: invalid ",
            "go: unknown ",
            "go: malformed ",
            "traceback (most recent call last)",
            "unhandled exception",
        ];
        foreach (var prefix in errorPrefixes)
        {
            if (lower.StartsWith(prefix, StringComparison.Ordinal))
            {
                return "ERROR";
            }
        }

        string[] errorContains =
        [
            " error:",
            " error[",
            " fatal:",
            "exception:",
            "failed to ",
            "failure:",
            "cannot find ",
            "could not ",
            "unable to ",
            "not recognized as",
            "command not found",
            "access is denied",
            "permission denied",
            "hash mismatch",
            "checksum mismatch",
            "installation failed",
            "build failed",
            "exit status ",
            "no such file or directory",
            "module not found",
            "econnrefused",
            "enotfound",
            "etimedout",
            "eacces",
            "eperm",
        ];
        foreach (var marker in errorContains)
        {
            if (lower.Contains(marker, StringComparison.Ordinal))
            {
                return "ERROR";
            }
        }

        // 2. Cek penanda warning -> WARN (amber)
        string[] warnPrefixes =
        [
            "warn:",
            "warn ",
            "warning:",
            "warning ",
            "npm warn",
            "caution:",
            "deprecated:",
        ];
        foreach (var prefix in warnPrefixes)
        {
            if (lower.StartsWith(prefix, StringComparison.Ordinal))
            {
                return "WARN";
            }
        }

        if (lower.Contains(" warning:", StringComparison.Ordinal) ||
            lower.Contains(" warning[", StringComparison.Ordinal) ||
            lower.Contains("deprecationwarning", StringComparison.Ordinal) ||
            lower.Contains("pip's dependency resolver", StringComparison.Ordinal))
        {
            return "WARN";
        }

        // 3. Baris progres/informasi standar pada stderr (Go, Cargo, Rustup, Git, uv, npm) -> STDOUT (netral)
        return "STDOUT";
    }

    private static async Task PumpStreamAsync(StreamReader reader, bool isStderr, BiLogger? log, CancellationToken ct)
    {
        while (true)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }
            var crIdx = line.LastIndexOf('\r');
            var frame = crIdx >= 0 ? line[(crIdx + 1)..] : line;
            var cleaned = ConPtyRunner.StripAnsi(frame).Trim();
            if (!string.IsNullOrEmpty(cleaned))
            {
                var level = isStderr ? ClassifyStderrLogLevel(cleaned) : "STDOUT";
                log?.Invoke(level, cleaned, cleaned);
            }
        }
    }

    public static async Task RunInstallerWithElevationFallbackAsync(
        string installer,
        IReadOnlyList<string> args,
        string? mergedPath,
        BiLogger? log,
        CancellationToken ct)
    {
        try
        {
            await RunStreamingCommandAsync(installer, args, mergedPath, log, ct).ConfigureAwait(false);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 740)
        {
            log?.Invoke("WARN",
                "Installer requires Administrator elevation, launching UAC prompt...",
                "Installer membutuhkan hak Administrator, menampilkan prompt UAC...");
            await RunElevatedViaPowerShellAsync(installer, args, ct).ConfigureAwait(false);
        }
    }

    private static async Task RunEncodedPowerShellAsync(
        string script,
        string? mergedPath,
        bool elevate,
        BiLogger? log,
        CancellationToken ct)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        string[] args = ["-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded];
        if (elevate)
        {
            await RunElevatedViaPowerShellAsync("powershell.exe", args, ct).ConfigureAwait(false);
        }
        else
        {
            await RunStreamingCommandAsync("powershell.exe", args, mergedPath, log, ct).ConfigureAwait(false);
        }
    }

    private static async Task RunElevatedViaPowerShellAsync(string filePath, IReadOnlyList<string> args, CancellationToken ct)
    {
        var quotedArgs = args.Select(a => $"'{a.Replace("'", "''")}'").ToArray();
        var argLiteral = quotedArgs.Length > 0 ? $"@({string.Join(", ", quotedArgs)})" : "@()";
        var psScript = $"$p = Start-Process -FilePath '{filePath.Replace("'", "''")}' -ArgumentList {argLiteral} -Verb RunAs -Wait -PassThru; exit $p.ExitCode";

        var (exitCode, stdout, stderr) = await RunProcessCaptureAsync(
            "powershell.exe",
            ["-NoProfile", "-NonInteractive", "-Command", psScript],
            null,
            ct).ConfigureAwait(false);

        if (exitCode != 0)
        {
            var msg = (stdout + " " + stderr).Trim();
            throw new ToolExitException(exitCode, string.IsNullOrEmpty(msg)
                ? $"Elevated process exited with code {exitCode}."
                : $"Elevated process exited with code {exitCode}: {msg}");
        }
    }

    /// <summary>
    /// Builds a cmd.exe /d /s /c command string that safely preserves quoted executable paths
    /// and quoted arguments containing spaces on Windows.
    /// </summary>
    public static string BuildCmdBatchArguments(string exe, IReadOnlyList<string> args)
    {
        if (string.IsNullOrWhiteSpace(exe) || exe.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            throw new ArgumentException("Invalid batch executable path.", nameof(exe));
        }

        var sb = new StringBuilder("/d /s /c \"");
        sb.Append('"').Append(exe.Replace("\"", "\\\"")).Append('"');

        foreach (var rawArg in args)
        {
            var arg = rawArg ?? string.Empty;
            if (arg.IndexOfAny(['\r', '\n', '\0']) >= 0)
            {
                throw new ArgumentException("Batch argument contains illegal control characters.", nameof(args));
            }

            sb.Append(' ');
            if (arg.Length == 0)
            {
                sb.Append("\"\"");
            }
            else if (arg.IndexOfAny([' ', '\t', '"', '&', '|', '<', '>', '^', '(', ')']) >= 0)
            {
                sb.Append('"').Append(arg.Replace("\"", "\\\"")).Append('"');
            }
            else
            {
                sb.Append(arg);
            }
        }

        sb.Append('"');
        return sb.ToString();
    }

    private static ProcessStartInfo BuildStartInfo(
        string exe,
        IReadOnlyList<string> args,
        string? mergedPath,
        bool redirect,
        IReadOnlyDictionary<string, string>? extraEnv = null)
    {
        var si = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
        };
        if (!string.IsNullOrEmpty(mergedPath))
        {
            si.Environment["PATH"] = mergedPath;
        }
        if (extraEnv is not null)
        {
            foreach (var kv in extraEnv)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                {
                    si.Environment[kv.Key] = kv.Value;
                }
            }
        }

        var isBatch = exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                      exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

        if (isBatch)
        {
            si.FileName = "cmd.exe";
            si.Arguments = BuildCmdBatchArguments(exe, args);
        }
        else
        {
            si.FileName = exe;
            foreach (var a in args)
            {
                si.ArgumentList.Add(a);
            }
        }
        return si;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessCaptureAsync(
        string exe,
        IReadOnlyList<string> args,
        string? mergedPath,
        CancellationToken ct)
    {
        var si = BuildStartInfo(exe, args, mergedPath, redirect: true);
        using var proc = new Process { StartInfo = si };
        if (!proc.Start())
        {
            return (-1, string.Empty, "Failed to start process.");
        }

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);

        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignore kill errors.
            }
            throw;
        }

        return (proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    private static async Task<string> RunVersionCmdAsync(string exe, string[] args, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            var (exitCode, stdout, stderr) = await RunProcessCaptureAsync(exe, args, PathManagerService.EffectiveProcessPath(), timeoutCts.Token).ConfigureAwait(false);
            var combined = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
            if (exitCode != 0 && string.IsNullOrWhiteSpace(combined))
            {
                return "Installed";
            }
            foreach (var line in combined.Replace("\r\n", "\n").Split('\n'))
            {
                var t = line.Trim();
                if (!string.IsNullOrEmpty(t))
                {
                    return t;
                }
            }
        }
        catch
        {
            // Return fallback label on timeout/error.
        }
        return "Installed";
    }

    private static async Task<string> RunFullOutputCmdAsync(string exe, string[] args, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            var (_, stdout, stderr) = await RunProcessCaptureAsync(exe, args, PathManagerService.EffectiveProcessPath(), timeoutCts.Token).ConfigureAwait(false);
            return (stdout + "\n" + stderr).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static Action<ProgressEvent>? WrapToolProgress(Action<ProgressEvent>? onProgress, string detail)
    {
        if (onProgress is null)
        {
            return null;
        }
        return ev => onProgress(ev with { Detail = detail });
    }

    private static bool IsExitCode(Exception ex, params long[] targets)
    {
        if (ex is ToolExitException tex)
        {
            var code = (long)tex.ExitCode;
            var uCode = (long)unchecked((uint)tex.ExitCode);
            foreach (var t in targets)
            {
                if (code == t || uCode == t || unchecked((uint)t) == uCode)
                {
                    return true;
                }
            }
        }

        var upper = ex.Message.ToUpperInvariant();
        foreach (var t in targets)
        {
            if (t == 0) continue;
            var hex = $"0X{unchecked((uint)t):X}";
            var dec = t.ToString();
            if (upper.Contains(hex, StringComparison.Ordinal) || upper.Contains(dec, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    // --- Discovery Helpers ---

    private static List<string> FindInstalledAppBinDirs(string baseDir)
    {
        var dirs = new List<string>();
        if (string.IsNullOrWhiteSpace(baseDir) || !Directory.Exists(baseDir))
        {
            return dirs;
        }

        (string App, string Sub, string Bin)[] specs =
        [
            ("go", "bin", "go.exe"),
            ("rust", "bin", "cargo.exe"),
            ("gcc", "bin", "gcc.exe"),
            ("node", "", "node.exe"),
            ("git", "cmd", "git.exe"),
            ("python", "", "python.exe"),
            ("python", "Scripts", "pip.exe"),
            ("dotnet", "", "dotnet.exe"),
        ];

        foreach (var (app, sub, bin) in specs)
        {
            var appRoot = Path.Combine(baseDir, app);
            if (!Directory.Exists(appRoot))
            {
                continue;
            }
            foreach (var verDir in Directory.EnumerateDirectories(appRoot))
            {
                var candidateDir = string.IsNullOrEmpty(sub) ? verDir : Path.Combine(verDir, sub);
                if (File.Exists(Path.Combine(candidateDir, bin)))
                {
                    dirs.Add(candidateDir);
                }
            }
        }
        return dirs;
    }

    private static string FindExecutableWithFallback(string baseDir, string appId, string subDir, string binaryName)
    {
        var inPath = FindInEffectivePath(binaryName);
        if (!string.IsNullOrEmpty(inPath))
        {
            return inPath;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] extras =
        [
            Path.Combine(home, "go", "bin", binaryName),
            Path.Combine(home, ".cargo", "bin", binaryName),
        ];
        foreach (var extra in extras)
        {
            if (File.Exists(extra))
            {
                return extra;
            }
        }

        var appRoot = Path.Combine(baseDir, appId);
        if (Directory.Exists(appRoot))
        {
            var matches = Directory.EnumerateDirectories(appRoot)
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => string.IsNullOrEmpty(subDir) ? Path.Combine(d, binaryName) : Path.Combine(d, subDir, binaryName))
                .Where(File.Exists)
                .ToList();
            if (matches.Count > 0)
            {
                return matches[^1];
            }
        }

        return string.Empty;
    }

    private static string FindGoBinTool(string binName)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cand = Path.Combine(home, "go", "bin", binName);
        return File.Exists(cand) ? cand : FindInEffectivePath(binName);
    }

    private static string FindCargoBinTool(string binName)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var cand = Path.Combine(home, ".cargo", "bin", binName);
        return File.Exists(cand) ? cand : FindInEffectivePath(binName);
    }

    private static string FindScoopCmd()
    {
        var inPath = FindInEffectivePath("scoop.cmd");
        if (!string.IsNullOrEmpty(inPath))
        {
            return inPath;
        }
        var scoopEnv = Environment.GetEnvironmentVariable("SCOOP");
        if (!string.IsNullOrWhiteSpace(scoopEnv))
        {
            var cand = Path.Combine(scoopEnv.Trim(), "shims", "scoop.cmd");
            if (File.Exists(cand)) return cand;
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var defaultCand = Path.Combine(home, "scoop", "shims", "scoop.cmd");
        return File.Exists(defaultCand) ? defaultCand : string.Empty;
    }

    private static string FindChocoExe()
    {
        var inPath = FindInEffectivePath("choco.exe");
        if (!string.IsNullOrEmpty(inPath))
        {
            return inPath;
        }
        var chocoEnv = Environment.GetEnvironmentVariable("ChocolateyInstall");
        if (!string.IsNullOrWhiteSpace(chocoEnv))
        {
            var cand = Path.Combine(chocoEnv.Trim(), "bin", "choco.exe");
            if (File.Exists(cand)) return cand;
        }
        const string defaultCand = @"C:\ProgramData\chocolatey\bin\choco.exe";
        return File.Exists(defaultCand) ? defaultCand : string.Empty;
    }

    private static string FindNpmCmd(string baseDir)
    {
        var inPath = FindInEffectivePath("npm.cmd");
        return !string.IsNullOrEmpty(inPath)
            ? inPath
            : FindExecutableWithFallback(baseDir, "node", string.Empty, "npm.cmd");
    }

    private static string FindPnpmBin(string baseDir)
    {
        foreach (var name in new[] { "pnpm.exe", "pnpm.cmd" })
        {
            var inPath = FindInEffectivePath(name);
            if (!string.IsNullOrEmpty(inPath)) return inPath;
        }
        var standalone = Path.Combine(PnpmInstallDir(), "pnpm.exe");
        if (File.Exists(standalone)) return standalone;

        var npmCmd = FindNpmCmd(baseDir);
        if (!string.IsNullOrEmpty(npmCmd))
        {
            var dir = Path.GetDirectoryName(npmCmd);
            if (!string.IsNullOrEmpty(dir))
            {
                var cand = Path.Combine(dir, "pnpm.cmd");
                if (File.Exists(cand)) return cand;
            }
        }
        return string.Empty;
    }

    private static string FindBunExe()
    {
        var inPath = FindInEffectivePath("bun.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;
        var cand = Path.Combine(BunInstallDir(), "bun.exe");
        return File.Exists(cand) ? cand : string.Empty;
    }

    private static string FindUvExe()
    {
        var inPath = FindInEffectivePath("uv.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var dir in new[] { UvInstallDir(), Path.Combine(home, ".cargo", "bin") })
        {
            var cand = Path.Combine(dir, "uv.exe");
            if (File.Exists(cand)) return cand;
        }
        return string.Empty;
    }

    private static string FindPythonExe(string baseDir)
    {
        var pathDirs = PathManagerService.SplitPathList(PathManagerService.EffectiveProcessPath());
        var fromPath = FirstUsableInDirs(pathDirs, ["python.exe", "python3.exe"]);
        if (!string.IsNullOrEmpty(fromPath)) return fromPath;

        var fallbackDirs = new List<string>();
        var pyRoot = Path.Combine(baseDir, "python");
        if (Directory.Exists(pyRoot))
        {
            fallbackDirs.AddRange(Directory.EnumerateDirectories(pyRoot).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase));
        }
        fallbackDirs.AddRange(StandardPythonDirs());
        return FirstUsableInDirs(fallbackDirs, ["python.exe", "python3.exe"]);
    }

    private static string FindPipExe(string baseDir)
    {
        var pathDirs = PathManagerService.SplitPathList(PathManagerService.EffectiveProcessPath());
        var fromPath = FirstUsableInDirs(pathDirs, PipBinaryNames);
        if (!string.IsNullOrEmpty(fromPath)) return fromPath;

        var pyExe = FindPythonExe(baseDir);
        if (!string.IsNullOrEmpty(pyExe))
        {
            var pyDir = Path.GetDirectoryName(pyExe) ?? string.Empty;
            var nearPy = FirstUsableInDirs([Path.Combine(pyDir, "Scripts"), pyDir], PipBinaryNames);
            if (!string.IsNullOrEmpty(nearPy)) return nearPy;
        }

        var candidateDirs = new List<string>();
        var pyRoot = Path.Combine(baseDir, "python");
        if (Directory.Exists(pyRoot))
        {
            foreach (var d in Directory.EnumerateDirectories(pyRoot).OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
            {
                candidateDirs.Add(Path.Combine(d, "Scripts"));
                candidateDirs.Add(d);
            }
        }
        foreach (var d in StandardPythonDirs())
        {
            candidateDirs.Add(Path.Combine(d, "Scripts"));
            candidateDirs.Add(d);
        }
        return FirstUsableInDirs(candidateDirs, PipBinaryNames);
    }

    private static IEnumerable<string> StandardPythonDirs()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
        {
            var pyLocalRoot = Path.Combine(local, "Programs", "Python");
            if (Directory.Exists(pyLocalRoot))
            {
                foreach (var d in Directory.EnumerateDirectories(pyLocalRoot, "Python*").OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    yield return d;
                }
            }
        }
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(pf) && Directory.Exists(pf))
        {
            foreach (var d in Directory.EnumerateDirectories(pf, "Python*").OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
            {
                yield return d;
            }
        }
    }

    private static string FindCargoExe(string baseDir)
    {
        var inPath = FindInEffectivePath("cargo.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;
        var cargoHome = Environment.GetEnvironmentVariable("CARGO_HOME");
        if (!string.IsNullOrWhiteSpace(cargoHome))
        {
            var cand = Path.Combine(cargoHome.Trim(), "bin", "cargo.exe");
            if (File.Exists(cand)) return cand;
        }
        return FindExecutableWithFallback(baseDir, "rust", "bin", "cargo.exe");
    }

    private static string FindRustupExe(string baseDir)
    {
        var inPath = FindInEffectivePath("rustup.exe");
        return !string.IsNullOrEmpty(inPath)
            ? inPath
            : FindExecutableWithFallback(baseDir, "rust", "bin", "rustup.exe");
    }

    private static string FindDotnetExe(string baseDir)
    {
        var inPath = FindInEffectivePath("dotnet.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(pf))
        {
            var cand = Path.Combine(pf, "dotnet", "dotnet.exe");
            if (File.Exists(cand)) return cand;
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            var cand = Path.Combine(home, ".dotnet", "dotnet.exe");
            if (File.Exists(cand)) return cand;
        }
        return FindExecutableWithFallback(baseDir, "dotnet", string.Empty, "dotnet.exe");
    }

    private static string FindPwshExe()
    {
        var inPath = FindInEffectivePath("pwsh.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;

        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(pf))
        {
            var stable = Path.Combine(pf, "PowerShell", "7", "pwsh.exe");
            if (File.Exists(stable)) return stable;
            var preview = Path.Combine(pf, "PowerShell", "7-preview", "pwsh.exe");
            if (File.Exists(preview)) return preview;
        }

        // Windows Store / winget App Execution Alias is a 0-byte reparse point; check File.Exists rather than FileInfo.Length > 0.
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
        {
            var winAppsAlias = Path.Combine(local, "Microsoft", "WindowsApps", "pwsh.exe");
            if (File.Exists(winAppsAlias)) return winAppsAlias;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            var dotnetTool = Path.Combine(home, ".dotnet", "tools", "pwsh.exe");
            if (File.Exists(dotnetTool)) return dotnetTool;
        }

        return string.Empty;
    }

    public static string FindWingetExe()
    {
        var inPath = FindInEffectivePath("winget.exe");
        if (!string.IsNullOrEmpty(inPath)) return inPath;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
        {
            var cand = Path.Combine(local, "Microsoft", "WindowsApps", "winget.exe");
            if (File.Exists(cand)) return cand;
        }
        return string.Empty;
    }

    public static string FindPkgMgrExe(string? managerId, string baseDir) =>
        (managerId ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "scoop" => FindScoopCmd(),
            "choco" => FindChocoExe(),
            "npm" => FindNpmCmd(baseDir),
            "pnpm" => FindPnpmBin(baseDir),
            "bun" => FindBunExe(),
            "uv" => FindUvExe(),
            "pip" => FindPipExe(baseDir),
            "cargo" => FindCargoExe(baseDir),
            "dotnet" => FindDotnetExe(baseDir),
            "psgallery" => FindPwshExe(),
            _ => string.Empty,
        };

    private static string BunInstallDir()
    {
        var custom = Environment.GetEnvironmentVariable("BUN_INSTALL");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            return Path.Combine(custom.Trim(), "bin");
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".bun", "bin");
    }

    private static string UvInstallDir()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "bin");
    }

    private static string PnpmInstallDir()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return !string.IsNullOrWhiteSpace(local)
            ? Path.Combine(local, "pnpm")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local", "pnpm");
    }

    private static string FindInEffectivePath(string binaryName)
    {
        foreach (var dir in PathManagerService.SplitPathList(PathManagerService.EffectiveProcessPath()))
        {
            var cand = Path.Combine(dir, binaryName);
            if (IsUsableBinary(cand))
            {
                return cand;
            }
        }
        return string.Empty;
    }

    private static string FirstUsableInDirs(IEnumerable<string> dirs, IReadOnlyList<string> names)
    {
        foreach (var rawDir in dirs)
        {
            var dir = rawDir.Trim();
            if (string.IsNullOrEmpty(dir)) continue;
            foreach (var name in names)
            {
                var cand = Path.Combine(dir, name);
                if (IsUsableBinary(cand))
                {
                    return cand;
                }
            }
        }
        return string.Empty;
    }

    private static bool IsUsableBinary(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return false;
            }
            // Windows App Execution Aliases in WindowsApps are 0-byte reparse points.
            if (info.Length == 0 && path.Contains(@"\microsoft\windowsapps\", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool PathContainsDir(string pathEnv, string dir)
    {
        var target = PathManagerService.NormalizePath(dir);
        if (string.IsNullOrEmpty(target))
        {
            return false;
        }
        foreach (var part in PathManagerService.SplitPathList(pathEnv))
        {
            if (string.Equals(PathManagerService.NormalizePath(part), target, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static List<ToolStatus> CloneStatuses(IEnumerable<ToolStatus> src) =>
        src.Select(s => new ToolStatus
        {
            Id = s.Id,
            Name = s.Name,
            Category = s.Category,
            Installed = s.Installed,
            Version = s.Version,
            RawVersion = s.RawVersion,
            LatestVersion = s.LatestVersion,
            VersionStatus = s.VersionStatus,
            Location = s.Location,
            BinDir = s.BinDir,
            InPath = s.InPath,
            Description = s.Description,
            CommandHint = s.CommandHint,
            Requires = s.Requires,
            DownloadSize = s.DownloadSize,
            DefaultVariant = s.DefaultVariant,
            Variants = s.Variants.Select(v => new ToolVariantStatus
            {
                Key = v.Key,
                Label = v.Label,
                Installed = v.Installed,
                Version = v.Version,
                RawVersion = v.RawVersion,
                LatestVersion = v.LatestVersion,
                VersionStatus = v.VersionStatus,
                Location = v.Location,
                CommandHint = v.CommandHint,
                DownloadSize = v.DownloadSize,
            }).ToList(),
        }).ToList();

    private sealed class ToolExitException(int exitCode, string message) : Exception(message)
    {
        public int ExitCode { get; } = exitCode;
    }
}
