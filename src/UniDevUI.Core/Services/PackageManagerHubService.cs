using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static partial class PackageManagerHubService
{
    public const string ManagerWinget = "winget";
    public const string ManagerScoop = "scoop";
    public const string ManagerChoco = "choco";
    public const string ManagerNpm = "npm";
    public const string ManagerPnpm = "pnpm";
    public const string ManagerBun = "bun";
    public const string ManagerUv = "uv";
    public const string ManagerPip = "pip";
    public const string ManagerCargo = "cargo";
    public const string ManagerDotnet = "dotnet";
    public const string ManagerPSGallery = "psgallery";

    public const string DefaultChocolateyFeedUrl = "https://community.chocolatey.org/api/v2";
    public const string DefaultPSGalleryFeedUrl = "https://www.powershellgallery.com/api/v2";
    private const string DefaultCratesIoUrl = "https://crates.io";
    private const string DefaultNuGetSearchUrl = "https://azuresearch-usnc.nuget.org";
    private const string DefaultNpmRegistryUrl = "https://registry.npmjs.org";
    private const string DefaultPyPiUrl = "https://pypi.org/pypi";

    public static readonly (string Id, string Name)[] SupportedManagers =
    [
        (ManagerScoop, "Scoop"),
        (ManagerChoco, "Chocolatey"),
        (ManagerNpm, "npm"),
        (ManagerPnpm, "pnpm"),
        (ManagerBun, "Bun"),
        (ManagerUv, "uv"),
        (ManagerPip, "pip"),
        (ManagerCargo, "Cargo"),
        (ManagerDotnet, ".NET Tool"),
        (ManagerPSGallery, "PSGallery"),
    ];

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient() =>
        HttpClientFactory.Create(TimeSpan.FromSeconds(12), "UniDevUI/2.0 (Package Manager Hub)");

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    public static string NormalizeManager(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim().ToLowerInvariant();
        return trimmed is "" or ManagerWinget or "msstore" ? ManagerWinget : trimmed;
    }

    public static bool IsSupportedExtraManager(string? id)
    {
        var norm = NormalizeManager(id);
        return SupportedManagers.Any(m => m.Id == norm);
    }

    public static bool IsCoreProtectedPackage(string? manager, string? pkgId)
    {
        var mgr = NormalizeManager(manager);
        var id = (pkgId ?? string.Empty).Trim().ToLowerInvariant();
        return (mgr == ManagerChoco && id == "chocolatey") ||
               (mgr == ManagerNpm && id == "npm") ||
               (mgr == ManagerPip && id is "pip" or "setuptools" or "wheel");
    }

    public static string IgnoreKey(string? manager, string? id)
    {
        var cleanId = (id ?? string.Empty).Trim();
        var mgr = NormalizeManager(manager);
        if (string.IsNullOrEmpty(mgr) || mgr == ManagerWinget)
        {
            return cleanId;
        }
        var prefix = mgr + ":";
        return cleanId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? cleanId
            : prefix + cleanId;
    }

    public static (string Manager, string RawId) SplitIgnoreKey(string? storedId, string? sourceHint)
    {
        var trimmed = (storedId ?? string.Empty).Trim();
        foreach (var spec in SupportedManagers)
        {
            var prefix = spec.Id + ":";
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return (spec.Id, trimmed[prefix.Length..].Trim());
            }
        }
        var src = NormalizeManager(sourceHint);
        return (!string.IsNullOrEmpty(src) && src != ManagerWinget)
            ? (src, trimmed)
            : (ManagerWinget, trimmed);
    }

    public static string FormatDisplayName(string? rawId, string? rawTitle)
    {
        var title = (rawTitle ?? string.Empty).Trim();
        var idTrimmed = (rawId ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(title) && !string.Equals(title, idTrimmed, StringComparison.OrdinalIgnoreCase))
        {
            return title;
        }
        var name = idTrimmed;
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }
        var slash = name.LastIndexOf('/');
        if (slash >= 0 && !name.StartsWith('@'))
        {
            name = name[(slash + 1)..];
        }
        name = IconDatabaseService.TrimSuffixFold(name, ".install");
        name = IconDatabaseService.TrimSuffixFold(name, ".portable");
        name = IconDatabaseService.TrimSuffixFold(name, ".app");
        name = name.Replace('-', ' ').Replace('_', ' ');

        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            if (words[i].Length > 0)
            {
                words[i] = char.ToUpperInvariant(words[i][0]) + words[i][1..];
            }
        }
        return string.Join(' ', words);
    }

    public static int ComputeSearchRelevanceScore(
        string? id,
        string? name,
        string? description,
        string? manager,
        bool installed,
        string? query)
    {
        var q = (query ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(q))
        {
            return 0;
        }

        var idLow = (id ?? string.Empty).Trim().ToLowerInvariant();
        var nameLow = (name ?? string.Empty).Trim().ToLowerInvariant();
        var descLow = (description ?? string.Empty).Trim().ToLowerInvariant();

        var idTail = idLow;
        var dot = idLow.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < idLow.Length)
        {
            idTail = idLow[(dot + 1)..];
        }
        var slash = idTail.LastIndexOf('/');
        if (slash >= 0 && slash + 1 < idTail.Length)
        {
            idTail = idTail[(slash + 1)..];
        }

        var score = 0;
        if (nameLow == q || idLow == q || idTail == q)
        {
            score += 1000;
        }
        else if (nameLow.StartsWith(q, StringComparison.Ordinal) || idTail.StartsWith(q, StringComparison.Ordinal))
        {
            score += 700;
        }
        else if (idLow.StartsWith(q, StringComparison.Ordinal))
        {
            score += 620;
        }
        else if (nameLow.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries).Contains(q))
        {
            score += 480;
        }
        else if (nameLow.Contains(q, StringComparison.Ordinal))
        {
            score += 320;
        }
        else if (idLow.Contains(q, StringComparison.Ordinal))
        {
            score += 220;
        }
        else if (descLow.Contains(q, StringComparison.Ordinal))
        {
            score += 80;
        }

        if (installed)
        {
            score += 40;
        }

        score += NormalizeManager(manager) switch
        {
            ManagerWinget => 30,
            ManagerScoop => 20,
            ManagerChoco => 15,
            _ => 5,
        };

        return score;
    }

    public static List<ManagerEnv> DetectManagerEnvs(string baseDir) =>
        SupportedManagers.Select(spec =>
        {
            var exe = ToolsService.FindPkgMgrExe(spec.Id, baseDir);
            return new ManagerEnv(spec.Id, spec.Name, !string.IsNullOrEmpty(exe), string.Empty, exe);
        }).ToList();

    public static async Task<(List<ManagerEnv> Envs, List<PackageEntry> Entries)> QueryAllInstalledAsync(
        string baseDir,
        CancellationToken ct = default)
    {
        var toolStatuses = await ToolsService.ListToolStatusesAsync(baseDir, ct).ConfigureAwait(false);
        var toolById = toolStatuses
            .Where(t => t.Category == "pkgmgr")
            .ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);

        var envs = new ManagerEnv[SupportedManagers.Length];
        var perMgr = new List<PackageEntry>[SupportedManagers.Length];
        using var sem = new SemaphoreSlim(6);

        var tasks = Enumerable.Range(0, SupportedManagers.Length).Select(async idx =>
        {
            var (mgrId, mgrName) = SupportedManagers[idx];
            toolById.TryGetValue(mgrId, out var tl);
            var exe = !string.IsNullOrEmpty(tl?.Location) ? tl!.Location : ToolsService.FindPkgMgrExe(mgrId, baseDir);
            envs[idx] = new ManagerEnv(
                mgrId,
                mgrName,
                !string.IsNullOrEmpty(exe),
                (tl?.Version ?? string.Empty).TrimStart('v', 'V'),
                exe);

            if (string.IsNullOrEmpty(exe))
            {
                perMgr[idx] = [];
                return;
            }

            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var listCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                listCts.CancelAfter(TimeSpan.FromSeconds(18));
                perMgr[idx] = await ListInstalledByManagerAsync(mgrId, exe, baseDir, listCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                perMgr[idx] = [];
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var all = new List<PackageEntry>();
        foreach (var rows in perMgr)
        {
            if (rows is null) continue;
            foreach (var r in rows)
            {
                if (string.IsNullOrEmpty(r.IconUrl))
                {
                    r.IconUrl = IconDatabaseService.Default.Lookup(r.Manager, r.Id, r.Name).Icon;
                }
                all.Add(r);
            }
        }
        return ([.. envs], all);
    }

    public static List<PackageEntry> AnnotateInstalledAcrossManagers(
        List<PackageEntry> rows,
        IReadOnlyList<string> managers,
        IReadOnlyList<PackageEntry> installed)
    {
        if (rows.Count == 0 || managers.Count == 0 || installed.Count == 0)
        {
            return rows;
        }

        var priority = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < managers.Count; i++)
        {
            var norm = NormalizeManager(managers[i]);
            priority.TryAdd(norm, i);
        }

        var instByKey = new Dictionary<string, PackageEntry>(StringComparer.OrdinalIgnoreCase);
        var instPrioByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in installed)
        {
            var mgr = NormalizeManager(item.Manager);
            if (!priority.TryGetValue(mgr, out var prio))
            {
                continue;
            }
            var key = item.Id.Trim();
            if (!instPrioByKey.TryGetValue(key, out var prevPrio) || prio < prevPrio)
            {
                instByKey[key] = item;
                instPrioByKey[key] = prio;
            }
        }

        foreach (var row in rows)
        {
            var key = row.Id.Trim();
            if (instByKey.TryGetValue(key, out var match))
            {
                row.Manager = NormalizeManager(match.Manager);
                row.Installed = true;
                row.InstalledVer = match.Version;
                var avail = row.Version.Trim();
                if (!string.IsNullOrEmpty(avail) &&
                    !string.IsNullOrEmpty(match.Version) &&
                    PathManagerService.CompareSemver(avail, match.Version) > 0)
                {
                    row.AvailableVer = avail;
                    row.HasUpdate = true;
                }
                else if (match.HasUpdate && !string.IsNullOrEmpty(match.AvailableVer))
                {
                    row.AvailableVer = match.AvailableVer;
                    row.HasUpdate = true;
                }
            }
        }
        return rows;
    }

    public static async Task<List<PackageEntry>> SearchPackagesAsync(
        string manager,
        string query,
        string baseDir,
        IReadOnlyList<PackageEntry> installed,
        CancellationToken ct = default)
    {
        var q = (query ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
        {
            return [];
        }

        var mgr = NormalizeManager(manager);
        var exe = ToolsService.FindPkgMgrExe(mgr, baseDir);

        List<PackageEntry> rows = mgr switch
        {
            ManagerScoop => await SearchScoopAsync(exe, baseDir, q, ct).ConfigureAwait(false),
            ManagerChoco => await SearchChocoAsync(exe, baseDir, q, ct).ConfigureAwait(false),
            ManagerNpm or ManagerPnpm or ManagerBun => await SearchNpmRegistryAsync(mgr, q, ct).ConfigureAwait(false),
            ManagerUv or ManagerPip => await SearchPyPiAsync(mgr, q, ct).ConfigureAwait(false),
            ManagerCargo => await SearchCargoAsync(DefaultCratesIoUrl, q, ct).ConfigureAwait(false),
            ManagerDotnet => await SearchDotnetNuGetAsync(DefaultNuGetSearchUrl, q, ct).ConfigureAwait(false),
            ManagerPSGallery => await SearchNuGetV2ODataAsync(DefaultPSGalleryFeedUrl, ManagerPSGallery, q, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Unsupported package manager: {manager}"),
        };

        foreach (var r in rows)
        {
            if (string.IsNullOrEmpty(r.IconUrl))
            {
                r.IconUrl = IconDatabaseService.Default.Lookup(mgr, r.Id, r.Name).Icon;
            }
        }
        return AnnotateInstalledAcrossManagers(rows, [mgr], installed);
    }

    public static async Task RunActionAsync(
        string manager,
        string pkgId,
        string? source,
        string mode,
        string baseDir,
        BiLogger? log,
        CancellationToken ct = default,
        CargoExecutionOptions? cargoOptions = null)
    {
        var mgr = NormalizeManager(manager);
        var id = (pkgId ?? string.Empty).Trim();
        if (!IsSafePackageId(mgr, id))
        {
            throw new ArgumentException($"Invalid or unsafe package identifier '{id}' for {mgr}.", nameof(pkgId));
        }

        var exe = ToolsService.FindPkgMgrExe(mgr, baseDir);
        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException($"{mgr} CLI not found; install it from Tab 1 -> Package Managers first.");
        }

        var normMode = (mode ?? "install").Trim().ToLowerInvariant();
        if (normMode == "uninstall" && IsCoreProtectedPackage(mgr, id))
        {
            throw new InvalidOperationException($"Refusing to uninstall core package manager component {id}.");
        }

        var envPath = ToolsService.BuildMergedEnvPath(baseDir);
        var elevateFallback = false;
        IReadOnlyList<string> args;

        switch (mgr)
        {
            case ManagerScoop:
                if (normMode == "update") args = ["update", id];
                else if (normMode == "uninstall") args = ["uninstall", id];
                else
                {
                    var src = (source ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(src) && !IsSafeSimplePkgId(src))
                    {
                        throw new ArgumentException($"Invalid Scoop bucket source '{src}'.", nameof(source));
                    }
                    var target = !string.IsNullOrEmpty(src) && !id.Contains('/') ? $"{src}/{id}" : id;
                    args = ["install", target];
                }
                break;
            case ManagerChoco:
                elevateFallback = true;
                args = normMode switch
                {
                    "update" => ["upgrade", id, "-y", "--no-progress"],
                    "uninstall" => ["uninstall", id, "-y", "--no-progress"],
                    _ => ["install", id, "-y", "--no-progress"],
                };
                break;
            case ManagerNpm:
                args = normMode == "uninstall" ? ["uninstall", "-g", id] : ["install", "-g", $"{id}@latest"];
                break;
            case ManagerPnpm:
                args = normMode == "uninstall" ? ["remove", "-g", id] : ["add", "-g", $"{id}@latest"];
                break;
            case ManagerBun:
                args = normMode == "uninstall" ? ["remove", "-g", id] : ["add", "-g", $"{id}@latest"];
                break;
            case ManagerUv:
                args = normMode switch
                {
                    "update" => ["tool", "upgrade", id],
                    "uninstall" => ["tool", "uninstall", id],
                    _ => ["tool", "install", id],
                };
                break;
            case ManagerPip:
                args = normMode == "uninstall"
                    ? ["uninstall", "-y", id]
                    : ["install", "--upgrade", id, "--disable-pip-version-check"];
                break;
            case ManagerCargo:
                if (normMode != "uninstall")
                {
                    await ToolsService.RunCargoInstallAsync(
                        exe,
                        id,
                        normMode,
                        baseDir,
                        cargoOptions,
                        log,
                        ct,
                        forceOnUpdate: false).ConfigureAwait(false);
                    return;
                }
                args = ["uninstall", id];
                break;
            case ManagerDotnet:
                args = normMode switch
                {
                    "update" => ["tool", "update", "-g", id],
                    "uninstall" => ["tool", "uninstall", "-g", id],
                    _ => ["tool", "install", "-g", id],
                };
                break;
            case ManagerPSGallery:
                var psCmd = normMode switch
                {
                    "update" => $"try {{ Update-PSResource -Name '{id}' -Scope CurrentUser -TrustRepository -Quiet -ErrorAction Stop }} catch {{ Update-Module -Name '{id}' -Force -ErrorAction Stop }}",
                    "uninstall" => $"try {{ Uninstall-PSResource -Name '{id}' -Quiet -ErrorAction Stop }} catch {{ Uninstall-Module -Name '{id}' -AllVersions -Force -ErrorAction Stop }}",
                    _ => $"try {{ Install-PSResource -Name '{id}' -Scope CurrentUser -TrustRepository -Quiet -ErrorAction Stop }} catch {{ Install-Module -Name '{id}' -Scope CurrentUser -Force -AllowClobber -ErrorAction Stop }}",
                };
                args = ["-NoProfile", "-NonInteractive", "-Command", psCmd];
                break;
            default:
                throw new NotSupportedException($"Unsupported package manager: {manager}");
        }

        var cmdLine = $"{exe} {string.Join(' ', args)}";
        log?.Invoke("CMD", cmdLine, cmdLine);

        if (elevateFallback)
        {
            await ToolsService.RunInstallerWithElevationFallbackAsync(exe, args, envPath, log, ct).ConfigureAwait(false);
        }
        else
        {
            await ToolsService.RunStreamingCommandAsync(exe, args, envPath, log, ct).ConfigureAwait(false);
        }
    }

    public static async Task<PackageDetails> GetPackageDetailsAsync(
        string manager,
        string pkgId,
        string? source,
        string baseDir,
        CancellationToken ct = default)
    {
        var mgr = NormalizeManager(manager);
        var id = (pkgId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(id))
        {
            throw new ArgumentException("Empty package ID.", nameof(pkgId));
        }

        if (mgr == ManagerWinget)
        {
            return await WingetService.ShowPackageDetailsAsync(id, source, true, ct).ConfigureAwait(false);
        }

        PackageDetails det = mgr switch
        {
            ManagerScoop => await GetScoopPackageDetailsAsync(id, source, baseDir, ct).ConfigureAwait(false),
            ManagerChoco => await GetNuGetV2PackageDetailsAsync(DefaultChocolateyFeedUrl, ManagerChoco, id, ct).ConfigureAwait(false),
            ManagerPSGallery => await GetNuGetV2PackageDetailsAsync(DefaultPSGalleryFeedUrl, ManagerPSGallery, id, ct).ConfigureAwait(false),
            ManagerNpm or ManagerPnpm or ManagerBun => await GetNpmPackageDetailsAsync(DefaultNpmRegistryUrl, mgr, id, ct).ConfigureAwait(false),
            ManagerUv or ManagerPip => await GetPyPiPackageDetailsAsync(DefaultPyPiUrl, mgr, id, ct).ConfigureAwait(false),
            ManagerCargo => await GetCargoPackageDetailsAsync(DefaultCratesIoUrl, id, ct).ConfigureAwait(false),
            ManagerDotnet => await GetDotnetPackageDetailsAsync(DefaultNuGetSearchUrl, id, ct).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Unsupported package manager: {manager}"),
        };

        if (string.IsNullOrEmpty(det.IconUrl))
        {
            det.IconUrl = IconDatabaseService.Default.Lookup(mgr, det.Id, det.Name).Icon;
        }
        return det;
    }

    // --- List Installed per Manager ---

    private static async Task<List<PackageEntry>> ListInstalledByManagerAsync(
        string mgrId,
        string exe,
        string baseDir,
        CancellationToken ct)
    {
        var envPath = ToolsService.BuildMergedEnvPath(baseDir);
        switch (mgrId)
        {
            case ManagerScoop:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["export"], envPath, ct).ConfigureAwait(false);
                    var rows = ParseScoopExport(outText);
                    if (rows.Count > 0)
                    {
                        var (_, statusOut) = await RunCaptureAsync(exe, ["status"], envPath, ct).ConfigureAwait(false);
                        var updates = ParseScoopStatus(statusOut);
                        foreach (var r in rows)
                        {
                            if (updates.TryGetValue(r.Id, out var avail) && !string.IsNullOrEmpty(avail))
                            {
                                r.AvailableVer = avail;
                                r.HasUpdate = true;
                            }
                        }
                    }
                    return rows;
                }
            case ManagerChoco:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["list", "-r"], envPath, ct).ConfigureAwait(false);
                    var rows = ParseChocoPipeList(outText);
                    if (rows.Count > 0)
                    {
                        var (_, outdatedRaw) = await RunCaptureAsync(exe, ["outdated", "-r"], envPath, ct).ConfigureAwait(false);
                        var updates = ParseChocoOutdated(outdatedRaw);
                        foreach (var r in rows)
                        {
                            if (updates.TryGetValue(r.Id, out var avail) && !string.IsNullOrEmpty(avail))
                            {
                                r.AvailableVer = avail;
                                r.HasUpdate = true;
                            }
                        }
                    }
                    return rows;
                }
            case ManagerNpm:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["ls", "-g", "--depth=0", "--json"], envPath, ct).ConfigureAwait(false);
                    var rows = ParseNpmGlobalJson(outText);
                    if (rows.Count > 0)
                    {
                        var (_, outdatedRaw) = await RunCaptureAsync(exe, ["outdated", "-g", "--json"], envPath, ct).ConfigureAwait(false);
                        var updates = ParseNpmOutdatedJson(outdatedRaw);
                        foreach (var r in rows)
                        {
                            if (updates.TryGetValue(r.Id, out var avail) &&
                                !string.IsNullOrEmpty(avail) &&
                                PathManagerService.CompareSemver(avail, r.Version) > 0)
                            {
                                r.AvailableVer = avail;
                                r.HasUpdate = true;
                            }
                        }
                    }
                    return rows;
                }
            case ManagerPnpm:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["ls", "-g", "--depth=0", "--json"], envPath, ct).ConfigureAwait(false);
                    var rows = ParsePnpmGlobalJson(outText);
                    await EnrichNpmLatestConcurrentlyAsync(rows, DefaultNpmRegistryUrl, ct).ConfigureAwait(false);
                    return rows;
                }
            case ManagerBun:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["pm", "ls", "-g"], envPath, ct).ConfigureAwait(false);
                    var rows = ParseBunGlobalList(outText);
                    await EnrichNpmLatestConcurrentlyAsync(rows, DefaultNpmRegistryUrl, ct).ConfigureAwait(false);
                    return rows;
                }
            case ManagerUv:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["tool", "list"], envPath, ct).ConfigureAwait(false);
                    var rows = ParseUvToolList(outText);
                    await EnrichPyPiLatestConcurrentlyAsync(rows, DefaultPyPiUrl, ct).ConfigureAwait(false);
                    return rows;
                }
            case ManagerPip:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["list", "--format=json", "--disable-pip-version-check"], envPath, ct).ConfigureAwait(false);
                    var rows = ParsePipListJson(outText);
                    if (rows.Count > 0)
                    {
                        var (_, outdatedRaw) = await RunCaptureAsync(exe, ["list", "--outdated", "--format=json", "--disable-pip-version-check"], envPath, ct).ConfigureAwait(false);
                        var updates = ParsePipOutdatedJson(outdatedRaw);
                        foreach (var r in rows)
                        {
                            if (updates.TryGetValue(r.Id, out var avail) &&
                                !string.IsNullOrEmpty(avail) &&
                                PathManagerService.CompareSemver(avail, r.Version) > 0)
                            {
                                r.AvailableVer = avail;
                                r.HasUpdate = true;
                            }
                        }
                    }
                    return rows;
                }
            case ManagerCargo:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["install", "--list"], envPath, ct).ConfigureAwait(false);
                    var rows = ParseCargoInstallList(outText);
                    await EnrichCargoCratesConcurrentlyAsync(rows, DefaultCratesIoUrl, ct).ConfigureAwait(false);
                    return rows;
                }
            case ManagerDotnet:
                {
                    var (_, outText) = await RunCaptureAsync(exe, ["tool", "list", "-g"], envPath, ct).ConfigureAwait(false);
                    var rows = ParseDotnetToolList(outText);
                    await EnrichDotnetToolsConcurrentlyAsync(rows, DefaultNuGetSearchUrl, ct).ConfigureAwait(false);
                    return rows;
                }
            case ManagerPSGallery:
                {
                    const string psCmd =
                        "try { Get-InstalledPSResource -ErrorAction Stop | ForEach-Object { \"$($_.Name)`t$($_.Version)`t$($_.Repository)\" } } " +
                        "catch { Get-InstalledModule -ErrorAction SilentlyContinue | ForEach-Object { \"$($_.Name)`t$($_.Version)`t$($_.Repository)\" } }";
                    var (_, outText) = await RunCaptureAsync(exe, ["-NoProfile", "-NonInteractive", "-Command", psCmd], envPath, ct).ConfigureAwait(false);
                    var rows = ParsePSGalleryInstalled(outText);
                    await EnrichPSGalleryUpdatesConcurrentlyAsync(rows, DefaultPSGalleryFeedUrl, ct).ConfigureAwait(false);
                    return rows;
                }
            default:
                return [];
        }
    }

    // --- Public Testable Parsers ---

    public static List<PackageEntry> ParseScoopExport(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        var braceIdx = trimmed.IndexOf('{');
        if (braceIdx > 0)
        {
            trimmed = trimmed[braceIdx..];
        }
        if (string.IsNullOrEmpty(trimmed))
        {
            return [];
        }
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (!doc.RootElement.TryGetProperty("apps", out var appsProp) || appsProp.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            var outList = new List<PackageEntry>();
            foreach (var a in appsProp.EnumerateArray())
            {
                var name = (a.TryGetProperty("Name", out var np) ? np.GetString() : null)?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(name)) continue;
                var ver = (a.TryGetProperty("Version", out var vp) ? vp.GetString() : null)?.Trim() ?? string.Empty;
                var src = (a.TryGetProperty("Source", out var sp) ? sp.GetString() : null)?.Trim() ?? string.Empty;
                outList.Add(new PackageEntry
                {
                    Manager = ManagerScoop,
                    Id = name,
                    Name = name,
                    Version = ver,
                    Source = src,
                });
            }
            return outList;
        }
        catch
        {
            return [];
        }
    }

    public static Dictionary<string, string> ParseScoopStatus(string? raw)
    {
        var outMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw)) return outMap;

        var pastHeader = false;
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (trimmed.StartsWith("----", StringComparison.Ordinal))
            {
                pastHeader = true;
                continue;
            }
            if (!pastHeader) continue;

            var fields = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 3 && !string.IsNullOrEmpty(fields[2]) &&
                !string.Equals(fields[2], fields[1], StringComparison.OrdinalIgnoreCase))
            {
                outMap[fields[0]] = fields[2];
            }
        }
        return outMap;
    }

    public static List<PackageEntry> ParseScoopSearch(string? raw)
    {
        var outList = new List<PackageEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return outList;

        var pastHeader = false;
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (trimmed.StartsWith("----", StringComparison.Ordinal))
            {
                pastHeader = true;
                continue;
            }
            if (!pastHeader) continue;

            var fields = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) continue;

            var id = fields[0].Trim();
            if (IsScoopStatusMessageLine(trimmed, id))
            {
                continue;
            }

            var src = fields.Length >= 3 ? fields[2] : string.Empty;
            var desc = fields.Length >= 4 ? "Binaries: " + string.Join(' ', fields.Skip(3)) : string.Empty;
            outList.Add(new PackageEntry
            {
                Manager = ManagerScoop,
                Id = id,
                Name = FormatDisplayName(id, string.Empty),
                Version = fields[1],
                Source = src,
                Description = desc,
                IconUrl = IconDatabaseService.Default.Lookup(ManagerScoop, id, id).Icon,
            });
            if (outList.Count >= 30) break;
        }
        return outList;
    }

    public static List<PackageEntry> ParseScoopSearchFast(string? raw)
    {
        var outList = new List<PackageEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return outList;

        var currentBucket = string.Empty;
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (trimmed.StartsWith('\''))
            {
                var endQuote = trimmed.IndexOf('\'', 1);
                if (endQuote > 0)
                {
                    currentBucket = trimmed[1..endQuote].Trim();
                }
                continue;
            }
            if (trimmed.StartsWith("Results from ", StringComparison.Ordinal) ||
                trimmed.StartsWith("----", StringComparison.Ordinal))
            {
                continue;
            }
            var fields = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) continue;

            var id = fields[0].Trim();
            if (IsScoopStatusMessageLine(trimmed, id))
            {
                continue;
            }

            var rawVerToken = fields[1].Trim();
            var isParenVer = rawVerToken.StartsWith('(') && rawVerToken.EndsWith(')');
            // scoop-search.exe emits package lines under a '<bucket>' bucket header with parenthesized versions like "git (2.47.0)".
            // Ignore top-level diagnostic / warning lines that appear outside any bucket and have non-version tokens.
            if (string.IsNullOrEmpty(currentBucket) && !isParenVer)
            {
                continue;
            }

            var ver = rawVerToken.Trim('(', ')');
            if (string.IsNullOrEmpty(id) || string.Equals(id, "Name", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(ver))
            {
                continue;
            }
            var desc = string.Empty;
            if (fields.Length >= 3)
            {
                var extra = string.Join(' ', fields.Skip(2));
                if (!string.IsNullOrEmpty(extra) && !extra.StartsWith("-->", StringComparison.Ordinal))
                {
                    desc = extra;
                }
            }
            outList.Add(new PackageEntry
            {
                Manager = ManagerScoop,
                Id = id,
                Name = FormatDisplayName(id, string.Empty),
                Version = ver,
                Source = currentBucket,
                Description = desc,
                IconUrl = IconDatabaseService.Default.Lookup(ManagerScoop, id, id).Icon,
            });
            if (outList.Count >= 35) break;
        }
        return outList;
    }

    private static bool IsScoopStatusMessageLine(string trimmedLine, string firstToken)
    {
        var token = firstToken.TrimEnd(':');
        if (token.Equals("WARN", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("WARNING", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("ERROR", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("INFO", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("DEBUG", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return trimmedLine.Contains("No matches found", StringComparison.OrdinalIgnoreCase) ||
               trimmedLine.StartsWith("Results from ", StringComparison.OrdinalIgnoreCase) ||
               trimmedLine.StartsWith("Checking ", StringComparison.OrdinalIgnoreCase);
    }

    public static List<PackageEntry> ParseChocoPipeList(string? raw)
    {
        var outList = new List<PackageEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return outList;

        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || !trimmed.Contains('|')) continue;
            var parts = trimmed.Split('|');
            if (parts.Length < 2) continue;
            var id = parts[0].Trim();
            var ver = parts[1].Trim();
            if (string.IsNullOrEmpty(id)) continue;

            outList.Add(new PackageEntry
            {
                Manager = ManagerChoco,
                Id = id,
                Name = FormatDisplayName(id, string.Empty),
                Version = ver,
                Source = ManagerChoco,
            });
            if (outList.Count >= 40) break;
        }
        return outList;
    }

    public static Dictionary<string, string> ParseChocoOutdated(string? raw)
    {
        var outMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw)) return outMap;

        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || !trimmed.Contains('|')) continue;
            var parts = trimmed.Split('|');
            if (parts.Length < 3) continue;
            var id = parts[0].Trim();
            var cur = parts[1].Trim();
            var avail = parts[2].Trim();
            var pinned = parts.Length >= 4 && string.Equals(parts[3].Trim(), "true", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(avail) && avail != cur && !pinned)
            {
                outMap[id] = avail;
            }
        }
        return outMap;
    }

    public static List<PackageEntry> ParseNpmGlobalJson(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return [];
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (!doc.RootElement.TryGetProperty("dependencies", out var deps) || deps.ValueKind != JsonValueKind.Object)
            {
                return [];
            }
            return MapDependenciesToEntries(ManagerNpm, deps);
        }
        catch
        {
            return [];
        }
    }

    public static Dictionary<string, string> ParseNpmOutdatedJson(string? raw)
    {
        var outMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == "{}") return outMap;

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return outMap;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                var cur = prop.Value.TryGetProperty("current", out var cp) ? (cp.GetString() ?? string.Empty).Trim() : string.Empty;
                var latest = prop.Value.TryGetProperty("latest", out var lp) ? (lp.GetString() ?? string.Empty).Trim() : string.Empty;
                if (!string.IsNullOrEmpty(prop.Name) && !string.IsNullOrEmpty(latest) && latest != cur)
                {
                    outMap[prop.Name] = latest;
                }
            }
        }
        catch
        {
            // Ignore invalid JSON.
        }
        return outMap;
    }

    public static List<PackageEntry> ParsePnpmGlobalJson(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return [];
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                var merged = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in deps.EnumerateObject())
                        {
                            var ver = prop.Value.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
                            merged[prop.Name] = ver;
                        }
                    }
                }
                return merged.Select(kv => new PackageEntry
                {
                    Manager = ManagerPnpm,
                    Id = kv.Key,
                    Name = kv.Key,
                    Version = kv.Value,
                    Source = ManagerPnpm,
                }).ToList();
            }
            if (doc.RootElement.TryGetProperty("dependencies", out var singleDeps) && singleDeps.ValueKind == JsonValueKind.Object)
            {
                return MapDependenciesToEntries(ManagerPnpm, singleDeps);
            }
        }
        catch
        {
            // Ignore malformed JSON.
        }
        return [];
    }

    private static List<PackageEntry> MapDependenciesToEntries(string mgr, JsonElement deps)
    {
        var entries = new List<PackageEntry>();
        foreach (var prop in deps.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            var ver = prop.Value.ValueKind == JsonValueKind.Object && prop.Value.TryGetProperty("version", out var vp)
                ? (vp.GetString() ?? string.Empty).Trim()
                : string.Empty;
            entries.Add(new PackageEntry
            {
                Manager = mgr,
                Id = prop.Name,
                Name = prop.Name,
                Version = ver,
                Source = mgr,
            });
        }
        return entries;
    }

    public static List<PackageEntry> ParseBunGlobalList(string? raw)
    {
        var outList = new List<PackageEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return outList;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var cleaned = line.Trim().TrimStart('├', '└', '│', '─', ' ', '\t').Trim();
            if (string.IsNullOrEmpty(cleaned) || !cleaned.Contains('@') || cleaned.Contains("node_modules", StringComparison.Ordinal))
            {
                continue;
            }
            var atIdx = cleaned.LastIndexOf('@');
            if (atIdx <= 0) continue;
            var name = cleaned[..atIdx].Trim();
            var ver = cleaned[(atIdx + 1)..].Trim();
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(ver) || !seen.Add(name)) continue;

            outList.Add(new PackageEntry
            {
                Manager = ManagerBun,
                Id = name,
                Name = name,
                Version = ver,
                Source = ManagerBun,
            });
        }
        return outList;
    }

    public static List<PackageEntry> ParseUvToolList(string? raw)
    {
        var outList = new List<PackageEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return outList;

        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            if (string.IsNullOrEmpty(line) || line.StartsWith(' ') || line.StartsWith('\t') || line.StartsWith('-'))
            {
                continue;
            }
            var trimmed = line.Trim();
            if (string.Equals(trimmed, "No tools installed", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var fields = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) continue;
            var name = fields[0];
            var ver = fields[1].Trim().TrimStart('v', 'V');
            outList.Add(new PackageEntry
            {
                Manager = ManagerUv,
                Id = name,
                Name = name,
                Version = ver,
                Source = "pypi",
            });
        }
        return outList;
    }

    public static List<PackageEntry> ParsePipListJson(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return [];
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            var outList = new List<PackageEntry>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var id = item.TryGetProperty("name", out var np) ? (np.GetString() ?? string.Empty).Trim() : string.Empty;
                var ver = item.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(ver)) continue;
                outList.Add(new PackageEntry
                {
                    Manager = ManagerPip,
                    Id = id,
                    Name = id,
                    Version = ver,
                    Source = "pypi",
                    IconUrl = IconDatabaseService.Default.Lookup(ManagerPip, id, id).Icon,
                });
            }
            return outList;
        }
        catch
        {
            return [];
        }
    }

    public static Dictionary<string, string> ParsePipOutdatedJson(string? raw)
    {
        var outMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == "[]") return outMap;
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return outMap;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var id = item.TryGetProperty("name", out var np) ? (np.GetString() ?? string.Empty).Trim() : string.Empty;
                var latest = item.TryGetProperty("latest_version", out var lp) ? (lp.GetString() ?? string.Empty).Trim() : string.Empty;
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(latest))
                {
                    outMap[id] = latest;
                }
            }
        }
        catch
        {
            // Ignore malformed JSON.
        }
        return outMap;
    }

    public static List<PackageEntry> ParseCargoInstallList(string? raw)
    {
        var outList = new List<PackageEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return outList;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            if (string.IsNullOrEmpty(line) || line.StartsWith(' ') || line.StartsWith('\t')) continue;
            var trimmed = line.Trim();
            if (!trimmed.EndsWith(':')) continue;
            trimmed = trimmed[..^1];
            var fields = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) continue;
            var id = fields[0].Trim();
            var ver = fields[1].Trim().TrimStart('v', 'V');
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(ver) || !seen.Add(id)) continue;

            outList.Add(new PackageEntry
            {
                Manager = ManagerCargo,
                Id = id,
                Name = FormatDisplayName(id, string.Empty),
                Version = ver,
                Source = "crates.io",
                IconUrl = IconDatabaseService.Default.Lookup(ManagerCargo, id, id).Icon,
            });
        }
        return outList;
    }

    public static List<PackageEntry> ParseDotnetToolList(string? raw)
    {
        var outList = new List<PackageEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return outList;

        var pastHeader = false;
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (trimmed.StartsWith("----", StringComparison.Ordinal))
            {
                pastHeader = true;
                continue;
            }
            if (!pastHeader) continue;

            var fields = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) continue;
            var id = fields[0].Trim();
            var ver = fields[1].Trim();
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(ver)) continue;

            outList.Add(new PackageEntry
            {
                Manager = ManagerDotnet,
                Id = id,
                Name = FormatDisplayName(id, string.Empty),
                Version = ver,
                Source = "nuget.org",
                IconUrl = IconDatabaseService.Default.Lookup(ManagerDotnet, id, id).Icon,
            });
        }
        return outList;
    }

    public static List<PackageEntry> ParsePSGalleryInstalled(string? raw)
    {
        var outList = new List<PackageEntry>();
        if (string.IsNullOrWhiteSpace(raw)) return outList;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || !trimmed.Contains('\t')) continue;
            var parts = trimmed.Split('\t');
            if (parts.Length < 2) continue;
            var id = parts[0].Trim();
            var ver = parts[1].Trim();
            var repo = parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]) ? parts[2].Trim() : "PSGallery";
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(ver) || !seen.Add(id)) continue;

            outList.Add(new PackageEntry
            {
                Manager = ManagerPSGallery,
                Id = id,
                Name = FormatDisplayName(id, string.Empty),
                Version = ver,
                Source = repo,
                IconUrl = IconDatabaseService.Default.Lookup(ManagerPSGallery, id, id).Icon,
            });
        }
        return outList;
    }

    // --- Search Implementations ---

    private static async Task<List<PackageEntry>> SearchScoopAsync(string exe, string baseDir, string q, CancellationToken ct)
    {
        var fastExe = FindScoopSearchExe(baseDir);
        var envPath = ToolsService.BuildMergedEnvPath(baseDir);
        if (!string.IsNullOrEmpty(fastExe))
        {
            using var fastCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            fastCts.CancelAfter(TimeSpan.FromSeconds(15));
            var (exitFast, outFast) = await RunCaptureAsync(fastExe, [q], envPath, fastCts.Token).ConfigureAwait(false);
            var fastRows = ParseScoopSearchFast(outFast);
            if (fastRows.Count > 0 ||
                (exitFast == 0 && (string.IsNullOrWhiteSpace(outFast) || outFast.Contains("No matches found", StringComparison.OrdinalIgnoreCase))))
            {
                return fastRows;
            }
        }

        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException("scoop.cmd not found; install Scoop from Tab 1 -> Package Managers.");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        var (exitCode, outText) = await RunCaptureAsync(exe, ["search", q], envPath, cts.Token).ConfigureAwait(false);
        var rows = ParseScoopSearch(outText);
        if (rows.Count == 0 && exitCode != 0)
        {
            throw new InvalidOperationException($"scoop search error (exit {exitCode})");
        }
        return rows;
    }

    private static async Task<List<PackageEntry>> SearchChocoAsync(string exe, string baseDir, string q, CancellationToken ct)
    {
        try
        {
            return await SearchNuGetV2ODataAsync(DefaultChocolateyFeedUrl, ManagerChoco, q, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Fall back to local choco CLI if OData feed is unreachable.
        }

        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException("choco.exe not found; install Chocolatey from Tab 1 -> Package Managers.");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        var (exitCode, outText) = await RunCaptureAsync(exe, ["search", q, "-r", "--page-size=25"], ToolsService.BuildMergedEnvPath(baseDir), cts.Token).ConfigureAwait(false);
        var rows = ParseChocoPipeList(outText);
        if (rows.Count == 0 && exitCode != 0)
        {
            throw new InvalidOperationException($"choco search error (exit {exitCode})");
        }
        return rows;
    }

    private static async Task<List<PackageEntry>> SearchNuGetV2ODataAsync(
        string feedBaseUrl,
        string mgrId,
        string q,
        CancellationToken ct)
    {
        var escapedTerm = Uri.EscapeDataString(q.Trim().Replace("'", "''"));
        var endpoint =
            $"{feedBaseUrl.TrimEnd('/')}/Search()?%24filter=IsLatestVersion&%24orderby=DownloadCount%20desc&searchTerm='{escapedTerm}'&targetFramework=''&includePrerelease=false&%24top=35";

        var entries = await FetchODataEntriesAsync(endpoint, ct).ConfigureAwait(false);
        var srcLabel = mgrId == ManagerPSGallery ? "PSGallery" : mgrId;
        var outList = new List<PackageEntry>(entries.Count);

        foreach (var e in entries)
        {
            if (string.IsNullOrEmpty(e.Id)) continue;
            var summary = FirstNonEmpty(e.Summary, e.PropsSummary, SummarizeText(e.PropsDescription, 200));
            var hp = FirstNonEmpty(IconDatabaseService.SanitizeHttpUrl(e.ProjectUrl), IconDatabaseService.SanitizeHttpUrl(e.GalleryDetailsUrl));
            var iconUrl = IconDatabaseService.SanitizeHttpUrl(e.IconUrl);
            if (string.IsNullOrEmpty(iconUrl))
            {
                iconUrl = IconDatabaseService.Default.Lookup(mgrId, e.Id, e.PropsTitle).Icon;
            }
            outList.Add(new PackageEntry
            {
                Manager = mgrId,
                Id = e.Id,
                Name = FormatDisplayName(e.Id, e.PropsTitle),
                Version = e.Version,
                Source = srcLabel,
                Description = summary,
                Homepage = hp,
                IconUrl = iconUrl,
            });
        }
        return outList;
    }

    private static async Task<List<PackageEntry>> SearchNpmRegistryAsync(string mgr, string q, CancellationToken ct)
    {
        var endpoint = $"{DefaultNpmRegistryUrl}/-/v1/search?text={Uri.EscapeDataString(q)}&size=25";
        using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
        var outList = new List<PackageEntry>();
        if (!doc.RootElement.TryGetProperty("objects", out var objects) || objects.ValueKind != JsonValueKind.Array)
        {
            return outList;
        }
        foreach (var obj in objects.EnumerateArray())
        {
            if (!obj.TryGetProperty("package", out var pkg)) continue;
            var name = pkg.TryGetProperty("name", out var np) ? (np.GetString() ?? string.Empty).Trim() : string.Empty;
            if (string.IsNullOrEmpty(name)) continue;
            var ver = pkg.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
            var desc = pkg.TryGetProperty("description", out var dp) ? (dp.GetString() ?? string.Empty).Trim() : string.Empty;
            var hp = string.Empty;
            if (pkg.TryGetProperty("links", out var links))
            {
                var linkHp = links.TryGetProperty("homepage", out var lhp) ? lhp.GetString() : null;
                var linkNpm = links.TryGetProperty("npm", out var lnp) ? lnp.GetString() : null;
                hp = FirstNonEmpty(IconDatabaseService.SanitizeHttpUrl(linkHp), IconDatabaseService.SanitizeHttpUrl(linkNpm));
            }
            outList.Add(new PackageEntry
            {
                Manager = mgr,
                Id = name,
                Name = name,
                Version = ver,
                Source = mgr,
                Description = desc,
                Homepage = hp,
            });
        }
        return outList;
    }

    private static async Task<List<PackageEntry>> SearchPyPiAsync(string mgr, string q, CancellationToken ct)
    {
        var slug = q.Trim();
        var candidates = new List<string> { slug };
        var alt = slug.ToLowerInvariant().Replace(' ', '-');
        if (!string.Equals(alt, slug, StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(alt);
        }

        var outList = new List<PackageEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cand in candidates)
        {
            try
            {
                var info = await FetchPyPiPackageAsync(DefaultPyPiUrl, cand, ct).ConfigureAwait(false);
                if (!seen.Add(info.Name)) continue;
                outList.Add(new PackageEntry
                {
                    Manager = mgr,
                    Id = info.Name,
                    Name = info.Name,
                    Version = info.Version,
                    Source = "pypi",
                    Description = info.Summary,
                    Homepage = info.Homepage,
                    IconUrl = IconDatabaseService.Default.Lookup(mgr, info.Name, info.Name).Icon,
                });
            }
            catch
            {
                // Continue with alternate slug.
            }
        }
        return outList;
    }

    private static async Task<List<PackageEntry>> SearchCargoAsync(string baseUrl, string q, CancellationToken ct)
    {
        var endpoint = $"{baseUrl.TrimEnd('/')}/api/v1/crates?q={Uri.EscapeDataString(q)}&per_page=25";
        using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
        var outList = new List<PackageEntry>();
        if (!doc.RootElement.TryGetProperty("crates", out var crates) || crates.ValueKind != JsonValueKind.Array)
        {
            return outList;
        }
        foreach (var c in crates.EnumerateArray())
        {
            var id = FirstNonEmpty(
                c.TryGetProperty("id", out var ip) ? ip.GetString() : null,
                c.TryGetProperty("name", out var np) ? np.GetString() : null);
            if (string.IsNullOrEmpty(id)) continue;

            var ver = FirstNonEmpty(
                c.TryGetProperty("max_stable_version", out var msp) ? msp.GetString() : null,
                c.TryGetProperty("newest_version", out var nvp) ? nvp.GetString() : null,
                c.TryGetProperty("max_version", out var mvp) ? mvp.GetString() : null);

            var hp = FirstNonEmpty(
                IconDatabaseService.SanitizeHttpUrl(c.TryGetProperty("homepage", out var hpp) ? hpp.GetString() : null),
                IconDatabaseService.SanitizeHttpUrl(c.TryGetProperty("repository", out var rp) ? rp.GetString() : null),
                IconDatabaseService.SanitizeHttpUrl(c.TryGetProperty("documentation", out var docp) ? docp.GetString() : null));

            var desc = c.TryGetProperty("description", out var dp) ? SummarizeText(dp.GetString(), 200) : string.Empty;
            outList.Add(new PackageEntry
            {
                Manager = ManagerCargo,
                Id = id,
                Name = FormatDisplayName(id, string.Empty),
                Version = ver,
                Source = "crates.io",
                Description = desc,
                Homepage = hp,
                IconUrl = IconDatabaseService.Default.Lookup(ManagerCargo, id, id).Icon,
            });
        }
        return outList;
    }

    private static async Task<List<PackageEntry>> SearchDotnetNuGetAsync(string baseUrl, string q, CancellationToken ct)
    {
        var endpoint = $"{baseUrl.TrimEnd('/')}/query?q={Uri.EscapeDataString(q)}&packageType=DotnetTool&take=25";
        using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
        var outList = new List<PackageEntry>();
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return outList;
        }
        foreach (var d in data.EnumerateArray())
        {
            var id = d.TryGetProperty("id", out var ip) ? (ip.GetString() ?? string.Empty).Trim() : string.Empty;
            if (string.IsNullOrEmpty(id)) continue;
            var title = d.TryGetProperty("title", out var tp) ? tp.GetString() : null;
            var ver = d.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
            var summary = d.TryGetProperty("summary", out var sp) ? sp.GetString() : null;
            var desc = d.TryGetProperty("description", out var dp) ? dp.GetString() : null;
            var projUrl = d.TryGetProperty("projectUrl", out var pup) ? pup.GetString() : null;
            var icon = IconDatabaseService.SanitizeHttpUrl(d.TryGetProperty("iconUrl", out var iup) ? iup.GetString() : null);
            if (string.IsNullOrEmpty(icon))
            {
                icon = IconDatabaseService.Default.Lookup(ManagerDotnet, id, title).Icon;
            }
            outList.Add(new PackageEntry
            {
                Manager = ManagerDotnet,
                Id = id,
                Name = FormatDisplayName(id, title),
                Version = ver,
                Source = "nuget.org",
                Description = FirstNonEmpty(SummarizeText(summary, 200), SummarizeText(desc, 200)),
                Homepage = FirstNonEmpty(IconDatabaseService.SanitizeHttpUrl(projUrl), $"https://www.nuget.org/packages/{Uri.EscapeDataString(id)}"),
                IconUrl = icon,
            });
        }
        return outList;
    }

    // --- Enrichment Helpers ---

    private static async Task EnrichNpmLatestConcurrentlyAsync(List<PackageEntry> rows, string baseUrl, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        using var sem = new SemaphoreSlim(6);
        var tasks = rows.Select(async row =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var endpoint = $"{baseUrl.TrimEnd('/')}/{row.Id}/latest";
                using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
                var latest = doc.RootElement.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
                if (string.IsNullOrEmpty(row.Description) && doc.RootElement.TryGetProperty("description", out var dp))
                {
                    row.Description = (dp.GetString() ?? string.Empty).Trim();
                }
                if (string.IsNullOrEmpty(row.Homepage) && doc.RootElement.TryGetProperty("homepage", out var hp))
                {
                    row.Homepage = (hp.GetString() ?? string.Empty).Trim();
                }
                if (!string.IsNullOrEmpty(latest) && !string.IsNullOrEmpty(row.Version) &&
                    PathManagerService.CompareSemver(latest, row.Version) > 0)
                {
                    row.AvailableVer = latest;
                    row.HasUpdate = true;
                }
            }
            catch { }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task EnrichPyPiLatestConcurrentlyAsync(List<PackageEntry> rows, string baseUrl, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        using var sem = new SemaphoreSlim(6);
        var tasks = rows.Select(async row =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var info = await FetchPyPiPackageAsync(baseUrl, row.Id, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(row.Description)) row.Description = info.Summary;
                if (string.IsNullOrEmpty(row.Homepage)) row.Homepage = info.Homepage;
                if (!string.IsNullOrEmpty(info.Version) && !string.IsNullOrEmpty(row.Version) &&
                    PathManagerService.CompareSemver(info.Version, row.Version) > 0)
                {
                    row.AvailableVer = info.Version;
                    row.HasUpdate = true;
                }
            }
            catch { }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task EnrichCargoCratesConcurrentlyAsync(List<PackageEntry> rows, string baseUrl, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        using var sem = new SemaphoreSlim(6);
        var tasks = rows.Select(async row =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var endpoint = $"{baseUrl.TrimEnd('/')}/api/v1/crates/{Uri.EscapeDataString(row.Id)}";
                using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
                if (!doc.RootElement.TryGetProperty("crate", out var crate)) return;
                var latest = FirstNonEmpty(
                    crate.TryGetProperty("max_stable_version", out var msp) ? msp.GetString() : null,
                    crate.TryGetProperty("newest_version", out var nvp) ? nvp.GetString() : null,
                    crate.TryGetProperty("max_version", out var mvp) ? mvp.GetString() : null);
                if (string.IsNullOrEmpty(row.Description) && crate.TryGetProperty("description", out var dp))
                {
                    row.Description = SummarizeText(dp.GetString(), 200);
                }
                if (string.IsNullOrEmpty(row.Homepage))
                {
                    row.Homepage = FirstNonEmpty(
                        IconDatabaseService.SanitizeHttpUrl(crate.TryGetProperty("homepage", out var hpp) ? hpp.GetString() : null),
                        IconDatabaseService.SanitizeHttpUrl(crate.TryGetProperty("repository", out var rp) ? rp.GetString() : null));
                }
                if (!string.IsNullOrEmpty(latest) && !string.IsNullOrEmpty(row.Version) &&
                    PathManagerService.CompareSemver(latest, row.Version) > 0)
                {
                    row.AvailableVer = latest;
                    row.HasUpdate = true;
                }
            }
            catch { }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task EnrichDotnetToolsConcurrentlyAsync(List<PackageEntry> rows, string baseUrl, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        using var sem = new SemaphoreSlim(6);
        var tasks = rows.Select(async row =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var endpoint = $"{baseUrl.TrimEnd('/')}/query?q=packageid:{Uri.EscapeDataString(row.Id.ToLowerInvariant())}&packageType=DotnetTool&take=3";
                using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return;
                foreach (var d in data.EnumerateArray())
                {
                    var id = d.TryGetProperty("id", out var ip) ? ip.GetString() : null;
                    if (!string.Equals(id, row.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    var latest = d.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
                    if (string.IsNullOrEmpty(row.IconUrl) && d.TryGetProperty("iconUrl", out var iup))
                    {
                        row.IconUrl = IconDatabaseService.SanitizeHttpUrl(iup.GetString());
                    }
                    if (!string.IsNullOrEmpty(latest) && !string.IsNullOrEmpty(row.Version) &&
                        PathManagerService.CompareSemver(latest, row.Version) > 0)
                    {
                        row.AvailableVer = latest;
                        row.HasUpdate = true;
                    }
                    break;
                }
            }
            catch { }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task EnrichPSGalleryUpdatesConcurrentlyAsync(List<PackageEntry> rows, string feedBaseUrl, CancellationToken ct)
    {
        if (rows.Count == 0) return;
        using var sem = new SemaphoreSlim(6);
        var tasks = rows.Select(async row =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var det = await GetNuGetV2PackageDetailsAsync(feedBaseUrl, ManagerPSGallery, row.Id, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(row.Description)) row.Description = SummarizeText(det.Description, 200);
                if (string.IsNullOrEmpty(row.Homepage)) row.Homepage = det.Homepage;
                if (string.IsNullOrEmpty(row.IconUrl)) row.IconUrl = det.IconUrl;
                if (!string.IsNullOrEmpty(det.Version) && !string.IsNullOrEmpty(row.Version) &&
                    PathManagerService.CompareSemver(det.Version, row.Version) > 0)
                {
                    row.AvailableVer = det.Version;
                    row.HasUpdate = true;
                }
            }
            catch { }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    // --- Package Details Helpers ---

    private static async Task<PackageDetails> GetScoopPackageDetailsAsync(string id, string? source, string baseDir, CancellationToken ct)
    {
        var manifestId = id;
        var bucketHint = (source ?? string.Empty).Trim();
        var slash = id.IndexOf('/');
        if (slash > 0 && slash + 1 < id.Length)
        {
            if (string.IsNullOrEmpty(bucketHint)) bucketHint = id[..slash].Trim();
            manifestId = id[(slash + 1)..].Trim();
        }

        var roots = new List<string>();
        var scoopEnv = Environment.GetEnvironmentVariable("SCOOP");
        if (!string.IsNullOrWhiteSpace(scoopEnv)) roots.Add(scoopEnv.Trim());
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile)) roots.Add(Path.Combine(profile, "scoop"));
        var scoopGlobal = Environment.GetEnvironmentVariable("SCOOP_GLOBAL");
        if (!string.IsNullOrWhiteSpace(scoopGlobal)) roots.Add(scoopGlobal.Trim());

        foreach (var root in roots)
        {
            var bucketsDir = Path.Combine(root, "buckets");
            if (!Directory.Exists(bucketsDir)) continue;
            if (!string.IsNullOrEmpty(bucketHint))
            {
                var cand = Path.Combine(bucketsDir, bucketHint, "bucket", $"{manifestId}.json");
                if (File.Exists(cand))
                {
                    return ParseScoopManifestFile(cand, id, bucketHint);
                }
            }
            foreach (var dir in Directory.EnumerateDirectories(bucketsDir))
            {
                var cand = Path.Combine(dir, "bucket", $"{manifestId}.json");
                if (File.Exists(cand))
                {
                    return ParseScoopManifestFile(cand, id, Path.GetFileName(dir));
                }
            }
        }

        var exe = ToolsService.FindPkgMgrExe(ManagerScoop, baseDir);
        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException("Scoop manifest not found locally and scoop CLI unavailable.");
        }

        var target = !string.IsNullOrEmpty(bucketHint) && !id.Contains('/') ? $"{bucketHint}/{id}" : id;
        var (_, outText) = await RunCaptureAsync(exe, ["info", target], ToolsService.BuildMergedEnvPath(baseDir), ct).ConfigureAwait(false);
        return new PackageDetails
        {
            Manager = ManagerScoop,
            Id = id,
            Name = FormatDisplayName(id, string.Empty),
            Source = FirstNonEmpty(bucketHint, ManagerScoop),
            Description = outText.Trim(),
            Loaded = !string.IsNullOrWhiteSpace(outText),
        };
    }

    private static PackageDetails ParseScoopManifestFile(string path, string id, string bucket)
    {
        var json = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return new PackageDetails
        {
            Manager = ManagerScoop,
            Id = id,
            Name = FormatDisplayName(id, string.Empty),
            Version = root.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty,
            Source = FirstNonEmpty(bucket, ManagerScoop),
            Description = root.TryGetProperty("description", out var dp) ? (dp.GetString() ?? string.Empty).Trim() : string.Empty,
            Homepage = IconDatabaseService.SanitizeHttpUrl(root.TryGetProperty("homepage", out var hp) ? hp.GetString() : null),
            License = root.TryGetProperty("license", out var lp) ? ExtractScoopLicense(lp) : string.Empty,
            Loaded = true,
        };
    }

    private static string ExtractScoopLicense(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String) return (el.GetString() ?? string.Empty).Trim();
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty("identifier", out var idp))
        {
            return (idp.GetString() ?? string.Empty).Trim();
        }
        return string.Empty;
    }

    private static async Task<PackageDetails> GetNuGetV2PackageDetailsAsync(
        string feedBaseUrl,
        string mgrId,
        string id,
        CancellationToken ct)
    {
        var escapedId = Uri.EscapeDataString(id.Trim().ToLowerInvariant().Replace("'", "''"));
        var endpoint =
            $"{feedBaseUrl.TrimEnd('/')}/Search()?%24filter=IsLatestVersion&%24orderby=DownloadCount%20desc&searchTerm='{escapedId}'&targetFramework=''&includePrerelease=false&%24top=10";

        var entries = await FetchODataEntriesAsync(endpoint, ct).ConfigureAwait(false);
        var chosen = entries.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))
                     ?? throw new KeyNotFoundException($"Package {id} not found on {mgrId} feed.");

        var tags = chosen.Tags.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var published = chosen.Published.Length > 10 ? chosen.Published[..10] : chosen.Published;
        var srcLabel = mgrId == ManagerPSGallery ? "PSGallery" : mgrId;

        return new PackageDetails
        {
            Manager = mgrId,
            Id = chosen.Id,
            Name = FormatDisplayName(chosen.Id, chosen.PropsTitle),
            Version = chosen.Version,
            Source = srcLabel,
            Publisher = chosen.Author,
            Author = chosen.Author,
            Description = FirstNonEmpty(chosen.PropsDescription, chosen.Summary),
            Homepage = FirstNonEmpty(IconDatabaseService.SanitizeHttpUrl(chosen.ProjectUrl), IconDatabaseService.SanitizeHttpUrl(chosen.GalleryDetailsUrl)),
            LicenseUrl = IconDatabaseService.SanitizeHttpUrl(chosen.LicenseUrl),
            ReleaseDate = published,
            ReleaseNotesUrl = IconDatabaseService.SanitizeHttpUrl(chosen.ReleaseNotesUrl),
            InstallerType = "nupkg",
            InstallerUrl = IconDatabaseService.SanitizeHttpUrl(chosen.ContentSrc),
            InstallerSize = chosen.PackageSize,
            InstallerSha256 = chosen.PackageHash,
            Tags = tags,
            DownloadCount = chosen.DownloadCount,
            IconUrl = IconDatabaseService.SanitizeHttpUrl(chosen.IconUrl),
            Loaded = true,
        };
    }

    private static async Task<PackageDetails> GetNpmPackageDetailsAsync(string baseUrl, string mgr, string id, CancellationToken ct)
    {
        var endpoint = $"{baseUrl.TrimEnd('/')}/{id}/latest";
        using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
        var root = doc.RootElement;

        var name = root.TryGetProperty("name", out var np) ? np.GetString() ?? id : id;
        var ver = root.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
        var desc = root.TryGetProperty("description", out var dp) ? (dp.GetString() ?? string.Empty).Trim() : string.Empty;
        var hp = IconDatabaseService.SanitizeHttpUrl(root.TryGetProperty("homepage", out var hpp) ? hpp.GetString() : null);
        if (string.IsNullOrEmpty(hp))
        {
            hp = $"https://www.npmjs.com/package/{Uri.EscapeDataString(id)}";
        }
        var license = root.TryGetProperty("license", out var lp) ? ExtractScoopLicense(lp) : string.Empty;
        var tags = new List<string>();
        if (root.TryGetProperty("keywords", out var kwp) && kwp.ValueKind == JsonValueKind.Array)
        {
            foreach (var k in kwp.EnumerateArray())
            {
                var s = k.GetString()?.Trim();
                if (!string.IsNullOrEmpty(s)) tags.Add(s);
            }
        }

        var tarball = string.Empty;
        var integrity = string.Empty;
        long unpackedSize = 0;
        if (root.TryGetProperty("dist", out var dist) && dist.ValueKind == JsonValueKind.Object)
        {
            tarball = IconDatabaseService.SanitizeHttpUrl(dist.TryGetProperty("tarball", out var tp) ? tp.GetString() : null);
            integrity = dist.TryGetProperty("integrity", out var inp) ? (inp.GetString() ?? string.Empty).Trim() : string.Empty;
            if (dist.TryGetProperty("unpackedSize", out var up) && up.TryGetInt64(out var sz))
            {
                unpackedSize = sz;
            }
        }

        return new PackageDetails
        {
            Manager = mgr,
            Id = name,
            Name = name,
            Version = ver,
            Source = mgr,
            Description = desc,
            Homepage = hp,
            License = license,
            InstallerType = "npm tarball",
            InstallerUrl = tarball,
            InstallerSize = unpackedSize,
            InstallerSha256 = integrity,
            Tags = tags,
            Loaded = true,
        };
    }

    private static async Task<PackageDetails> GetPyPiPackageDetailsAsync(string baseUrl, string mgr, string id, CancellationToken ct)
    {
        var info = await FetchPyPiPackageAsync(baseUrl, id, ct).ConfigureAwait(false);
        return new PackageDetails
        {
            Manager = mgr,
            Id = info.Name,
            Name = info.Name,
            Version = info.Version,
            Source = "pypi",
            Author = info.Author,
            Description = info.Description,
            Homepage = info.Homepage,
            License = info.License,
            InstallerType = "wheel / sdist",
            Loaded = true,
        };
    }

    private static async Task<PackageDetails> GetCargoPackageDetailsAsync(string baseUrl, string id, CancellationToken ct)
    {
        var endpoint = $"{baseUrl.TrimEnd('/')}/api/v1/crates/{Uri.EscapeDataString(id)}";
        using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
        var crate = doc.RootElement.GetProperty("crate");
        var pkgId = crate.TryGetProperty("id", out var ip) ? ip.GetString() ?? id : id;
        var ver = FirstNonEmpty(
            crate.TryGetProperty("max_stable_version", out var msp) ? msp.GetString() : null,
            crate.TryGetProperty("max_version", out var mvp) ? mvp.GetString() : null);
        var desc = crate.TryGetProperty("description", out var dp) ? (dp.GetString() ?? string.Empty).Trim() : string.Empty;
        var hp = FirstNonEmpty(
            IconDatabaseService.SanitizeHttpUrl(crate.TryGetProperty("homepage", out var hpp) ? hpp.GetString() : null),
            IconDatabaseService.SanitizeHttpUrl(crate.TryGetProperty("repository", out var rp) ? rp.GetString() : null));
        long dlCount = crate.TryGetProperty("downloads", out var dlp) && dlp.TryGetInt64(out var dlv) ? dlv : 0;

        return new PackageDetails
        {
            Manager = ManagerCargo,
            Id = pkgId,
            Name = FormatDisplayName(pkgId, string.Empty),
            Version = ver,
            Source = "crates.io",
            Description = desc,
            Homepage = hp,
            InstallerType = "crate",
            DownloadCount = dlCount,
            Loaded = true,
        };
    }

    private static async Task<PackageDetails> GetDotnetPackageDetailsAsync(string baseUrl, string id, CancellationToken ct)
    {
        var endpoint = $"{baseUrl.TrimEnd('/')}/query?q=packageid:{Uri.EscapeDataString(id.ToLowerInvariant())}&packageType=DotnetTool&take=3";
        using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in data.EnumerateArray())
            {
                var did = d.TryGetProperty("id", out var ip) ? ip.GetString() ?? string.Empty : string.Empty;
                if (!string.Equals(did, id, StringComparison.OrdinalIgnoreCase)) continue;
                var title = d.TryGetProperty("title", out var tp) ? tp.GetString() : null;
                var ver = d.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
                var desc = d.TryGetProperty("description", out var dp) ? dp.GetString() : null;
                var sum = d.TryGetProperty("summary", out var sp) ? sp.GetString() : null;
                var projUrl = d.TryGetProperty("projectUrl", out var pup) ? pup.GetString() : null;
                var icon = IconDatabaseService.SanitizeHttpUrl(d.TryGetProperty("iconUrl", out var iup) ? iup.GetString() : null);
                long dlCount = d.TryGetProperty("totalDownloads", out var tdp) && tdp.TryGetInt64(out var tdv) ? tdv : 0;

                return new PackageDetails
                {
                    Manager = ManagerDotnet,
                    Id = did,
                    Name = FormatDisplayName(did, title),
                    Version = ver,
                    Source = "nuget.org",
                    Description = FirstNonEmpty(desc, sum),
                    Homepage = FirstNonEmpty(IconDatabaseService.SanitizeHttpUrl(projUrl), $"https://www.nuget.org/packages/{Uri.EscapeDataString(did)}"),
                    InstallerType = "dotnet tool",
                    DownloadCount = dlCount,
                    IconUrl = icon,
                    Loaded = true,
                };
            }
        }
        throw new KeyNotFoundException($"dotnet tool {id} not found on NuGet.");
    }

    // --- Network & Feed Helpers ---

    private sealed record PyPiInfo(string Name, string Version, string Summary, string Description, string Homepage, string Author, string License);

    private static async Task<PyPiInfo> FetchPyPiPackageAsync(string baseUrl, string pkgName, CancellationToken ct)
    {
        var endpoint = $"{baseUrl.TrimEnd('/')}/{Uri.EscapeDataString(pkgName)}/json";
        using var doc = await FetchJsonAsync(endpoint, ct).ConfigureAwait(false);
        var info = doc.RootElement.GetProperty("info");
        var name = info.TryGetProperty("name", out var np) ? (np.GetString() ?? pkgName).Trim() : pkgName;
        var ver = info.TryGetProperty("version", out var vp) ? (vp.GetString() ?? string.Empty).Trim() : string.Empty;
        var sum = info.TryGetProperty("summary", out var sp) ? (sp.GetString() ?? string.Empty).Trim() : string.Empty;
        var desc = info.TryGetProperty("description", out var dp) ? (dp.GetString() ?? string.Empty).Trim() : sum;
        var hp = FirstNonEmpty(
            IconDatabaseService.SanitizeHttpUrl(info.TryGetProperty("home_page", out var hpp) ? hpp.GetString() : null),
            IconDatabaseService.SanitizeHttpUrl(info.TryGetProperty("package_url", out var pup) ? pup.GetString() : null));
        var author = info.TryGetProperty("author", out var ap) ? (ap.GetString() ?? string.Empty).Trim() : string.Empty;
        var lic = info.TryGetProperty("license", out var lp) ? (lp.GetString() ?? string.Empty).Trim() : string.Empty;
        return new PyPiInfo(name, ver, sum, desc, hp, author, lic);
    }

    private sealed record ODataEntry(
        string Id,
        string Version,
        string PropsTitle,
        string Summary,
        string PropsSummary,
        string PropsDescription,
        string Author,
        string ProjectUrl,
        string GalleryDetailsUrl,
        string IconUrl,
        string LicenseUrl,
        string ReleaseNotesUrl,
        string Published,
        string Tags,
        string ContentSrc,
        long PackageSize,
        string PackageHash,
        long DownloadCount);

    private static async Task<List<ODataEntry>> FetchODataEntriesAsync(string endpoint, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.Accept.ParseAdd("application/atom+xml,application/xml,text/xml");
        using var resp = await Http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} from {endpoint}");
        }

        var xmlText = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
        var xdoc = XDocument.Parse(xmlText);
        var entries = new List<ODataEntry>();

        foreach (var entryEl in xdoc.Descendants().Where(e => e.Name.LocalName == "entry"))
        {
            var atomId = ElementValue(entryEl, "id");
            var title = ElementValue(entryEl, "title");
            var summary = ElementValue(entryEl, "summary");
            var authorEl = entryEl.Elements().FirstOrDefault(e => e.Name.LocalName == "author");
            var authorName = authorEl is not null ? ElementValue(authorEl, "name") : string.Empty;
            var contentSrc = entryEl.Elements().FirstOrDefault(e => e.Name.LocalName == "content")?.Attribute("src")?.Value?.Trim() ?? string.Empty;

            var propsEl = entryEl.Descendants().FirstOrDefault(e => e.Name.LocalName == "properties");
            var propsTitle = propsEl is not null ? ElementValue(propsEl, "Title") : string.Empty;
            var ver = propsEl is not null ? ElementValue(propsEl, "Version") : string.Empty;
            var propsSum = propsEl is not null ? ElementValue(propsEl, "Summary") : string.Empty;
            var propsDesc = propsEl is not null ? ElementValue(propsEl, "Description") : string.Empty;
            var projUrl = propsEl is not null ? ElementValue(propsEl, "ProjectUrl") : string.Empty;
            var galUrl = propsEl is not null ? ElementValue(propsEl, "GalleryDetailsUrl") : string.Empty;
            var iconUrl = propsEl is not null ? ElementValue(propsEl, "IconUrl") : string.Empty;
            var licUrl = propsEl is not null ? ElementValue(propsEl, "LicenseUrl") : string.Empty;
            var relNotesUrl = propsEl is not null ? ElementValue(propsEl, "ReleaseNotesUrl") : string.Empty;
            var published = propsEl is not null ? ElementValue(propsEl, "Published") : string.Empty;
            var tags = propsEl is not null ? ElementValue(propsEl, "Tags") : string.Empty;
            var pkgHash = propsEl is not null ? ElementValue(propsEl, "PackageHash") : string.Empty;
            long.TryParse(propsEl is not null ? ElementValue(propsEl, "PackageSize") : string.Empty, out var pkgSize);
            long.TryParse(propsEl is not null ? ElementValue(propsEl, "DownloadCount") : string.Empty, out var dlCount);

            var pkgId = title;
            if (string.IsNullOrEmpty(pkgId))
            {
                const string marker = "Id='";
                var idx = atomId.IndexOf(marker, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    var rest = atomId[(idx + marker.Length)..];
                    var end = rest.IndexOf('\'');
                    if (end > 0) pkgId = rest[..end].Trim();
                }
            }

            entries.Add(new ODataEntry(
                pkgId, ver, propsTitle, summary, propsSum, propsDesc, authorName,
                projUrl, galUrl, iconUrl, licUrl, relNotesUrl, published, tags,
                contentSrc, pkgSize, pkgHash, dlCount));
        }
        return entries;
    }

    private static string ElementValue(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value.Trim() ?? string.Empty;

    private static async Task<JsonDocument> FetchJsonAsync(string endpoint, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.Accept.ParseAdd("application/json");
        using var resp = await Http.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} from {endpoint}");
        }
        var json = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
        return JsonDocument.Parse(json);
    }

    private static string FindScoopSearchExe(string baseDir)
    {
        var candidates = new List<string>();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            candidates.Add(Path.Combine(profile, "scoop", "shims", "scoop-search.exe"));
        }
        var scoopRoot = Environment.GetEnvironmentVariable("SCOOP");
        if (!string.IsNullOrWhiteSpace(scoopRoot))
        {
            candidates.Add(Path.Combine(scoopRoot.Trim(), "shims", "scoop-search.exe"));
        }
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            candidates.Add(Path.Combine(baseDir, "scoop", "shims", "scoop-search.exe"));
        }
        foreach (var cand in candidates)
        {
            if (File.Exists(cand)) return cand;
        }
        foreach (var dir in PathManagerService.SplitPathList(PathManagerService.EffectiveProcessPath()))
        {
            var cand = Path.Combine(dir, "scoop-search.exe");
            if (File.Exists(cand)) return cand;
        }
        return string.Empty;
    }

    private static async Task<(int ExitCode, string Output)> RunCaptureAsync(
        string exe,
        IReadOnlyList<string> args,
        string? mergedPath,
        CancellationToken ct)
    {
        var si = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (!string.IsNullOrEmpty(mergedPath))
        {
            si.Environment["PATH"] = mergedPath;
        }

        var isBatch = exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                      exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);

        if (isBatch)
        {
            si.FileName = "cmd.exe";
            si.Arguments = ToolsService.BuildCmdBatchArguments(exe, args);
        }
        else
        {
            si.FileName = exe;
            foreach (var a in args) si.ArgumentList.Add(a);
        }

        using var proc = new Process { StartInfo = si };
        if (!proc.Start())
        {
            return (-1, string.Empty);
        }

        var t1 = proc.StandardOutput.ReadToEndAsync(ct);
        var t2 = proc.StandardError.ReadToEndAsync(ct);
        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        var stdout = await t1.ConfigureAwait(false);
        var stderr = await t2.ConfigureAwait(false);
        return (proc.ExitCode, string.IsNullOrWhiteSpace(stdout) ? stderr : stdout);
    }

    public static bool IsSafePackageId(string? manager, string? pkgId)
    {
        var id = (pkgId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(id) || id.Length > 128 || id.StartsWith('-'))
        {
            return false;
        }

        foreach (var ch in id)
        {
            if (char.IsWhiteSpace(ch) || ch is '&' or '|' or ';' or '>' or '<' or '^' or '%' or '!' or '"' or '\'' or '`' or '$' or '(' or ')' or '\\' or '\0')
            {
                return false;
            }
        }

        var mgr = NormalizeManager(manager);
        switch (mgr)
        {
            case ManagerNpm:
            case ManagerPnpm:
            case ManagerBun:
                if (id.StartsWith('@'))
                {
                    var slash = id.IndexOf('/');
                    if (slash <= 1 || slash == id.Length - 1 || id.IndexOf('/', slash + 1) >= 0)
                    {
                        return false;
                    }
                    var scope = id[1..slash];
                    var name = id[(slash + 1)..];
                    return IsSafeSimplePkgId(scope) && IsSafeSimplePkgId(name);
                }
                return IsSafeSimplePkgId(id);

            case ManagerScoop:
                if (id.Contains('/'))
                {
                    var slash = id.IndexOf('/');
                    if (slash <= 0 || slash == id.Length - 1 || id.IndexOf('/', slash + 1) >= 0)
                    {
                        return false;
                    }
                    var bucket = id[..slash];
                    var app = id[(slash + 1)..];
                    return IsSafeSimplePkgId(bucket) && IsSafeSimplePkgId(app);
                }
                return IsSafeSimplePkgId(id);

            default:
                return id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+');
        }
    }

    private static bool IsSafeSimplePkgId(string id) =>
        !string.IsNullOrEmpty(id) &&
        id.Length <= 128 &&
        !id.StartsWith('-') &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        return string.Empty;
    }

    private static string SummarizeText(string? raw, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var clean = HtmlTagRegex().Replace(raw, " ");
        clean = string.Join(' ', clean.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length <= maxLen) return clean;
        return clean[..(maxLen - 1)] + "…";
    }
}
