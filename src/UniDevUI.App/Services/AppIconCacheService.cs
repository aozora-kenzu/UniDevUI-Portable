using System.Collections.Concurrent;
using System.Text;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using Svg.Skia;
using UniDevUI.Core.Models;
using UniDevUI.Core.Services;

namespace UniDevUI.App.Services;

public sealed class AppIconCacheService
{
    private const int MaxIconBytes = 1024 * 1024;
    private const int MaxMemCacheEntries = 1024;
    private const int IconifyOfflineFailureThreshold = 2;
    private static readonly TimeSpan IconifyCooldownDuration = TimeSpan.FromSeconds(60);
    private static readonly HttpClient Http = CreateHttpClient();

    private sealed class CacheSlot(Bitmap? bitmap, long accessTick)
    {
        public Bitmap? Bitmap { get; } = bitmap;
        private long _lastAccessTick = accessTick;
        public long LastAccessTick => Volatile.Read(ref _lastAccessTick);
        public void Touch(long tick) => Volatile.Write(ref _lastAccessTick, tick);
    }

    private readonly ConcurrentDictionary<string, CacheSlot> _memCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _fetchGate = new(6, 6);
    private readonly SemaphoreSlim _iconifyGate = new(6, 6);
    private readonly Lazy<Bitmap?> _defaultAppIcon = new(() => TryLoadBundledSvgAsset("_default-app"));
    private readonly string _cacheDir;
    private readonly string _svgCacheDir;
    private volatile SystemIconCatalog _systemIconCatalog = SystemIconCatalog.Empty;
    private long _iconifyRateLimitedUntilTicks;
    private int _iconifyConsecutiveNetworkFailures;
    private long _cacheAccessSeq;

    public static AppIconCacheService Default { get; } = new();

    /// <summary>
    /// Returns the bundled fluent-color:apps-48 fallback icon used when no package-specific icon is available.
    /// </summary>
    public Bitmap? GetDefaultAppIcon() => _defaultAppIcon.Value;

    /// <summary>
    /// Refreshes the installed Windows system icon index (Registry DisplayIcon / InstallLocation / MSIX AppxManifest).
    /// </summary>
    public void UpdateSystemIconCatalog(IReadOnlyList<RegistryAppEntry> regApps)
    {
        _systemIconCatalog = new SystemIconCatalog(regApps);
        InvalidatePackageCache();
    }

    public AppIconCacheService(string? cacheDir = null, string? svgCacheDir = null)
    {
        var appBaseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var portableDataDir = Path.Combine(appBaseDir, "data");

        _cacheDir = !string.IsNullOrWhiteSpace(cacheDir)
            ? cacheDir
            : Path.Combine(portableDataDir, "icon_cache");

        _svgCacheDir = !string.IsNullOrWhiteSpace(svgCacheDir)
            ? svgCacheDir
            : IconDatabaseService.DefaultPortableSvgDir(appBaseDir);
    }

    private static HttpClient CreateHttpClient() =>
        HttpClientFactory.Create(TimeSpan.FromSeconds(8), "UniDevUI/2.0 (App Icon Cache)");

    private bool TryGetCacheEntry(string key, out Bitmap? value)
    {
        if (_memCache.TryGetValue(key, out var slot))
        {
            slot.Touch(Interlocked.Increment(ref _cacheAccessSeq));
            value = slot.Bitmap;
            return true;
        }
        value = null;
        return false;
    }

    private static int GetEvictionTier(string key, CacheSlot slot)
    {
        if (slot.Bitmap is null) return 0;
        if (key.StartsWith("pkg:", StringComparison.OrdinalIgnoreCase)) return 1;
        if (!key.StartsWith("asset:", StringComparison.OrdinalIgnoreCase)) return 2;
        return 3;
    }

    private void SetCacheEntry(string key, Bitmap? value)
    {
        var tick = Interlocked.Increment(ref _cacheAccessSeq);
        if (_memCache.Count >= MaxMemCacheEntries && !_memCache.ContainsKey(key))
        {
            // Eviksi bertingkat LRU: hapus entri negatif dulu, lalu pkg:*, lalu cache eksternal, lindungi asset:* bundled.
            var candidates = _memCache
                .Select(kv => (kv.Key, Tier: GetEvictionTier(kv.Key, kv.Value), Tick: kv.Value.LastAccessTick))
                .OrderBy(x => x.Tier)
                .ThenBy(x => x.Tick)
                .Take(192)
                .ToList();

            foreach (var c in candidates)
            {
                _memCache.TryRemove(c.Key, out _);
            }
        }
        _memCache[key] = new CacheSlot(value, tick);
    }

    /// <summary>
    /// Clears cached package-to-bitmap mappings (e.g. after UniGetUI icon database finishes syncing)
    /// while preserving decoded URL/file/asset bitmaps.
    /// </summary>
    public void InvalidatePackageCache()
    {
        foreach (var key in _memCache.Keys)
        {
            if (key.StartsWith("pkg:", StringComparison.OrdinalIgnoreCase))
            {
                _memCache.TryRemove(key, out _);
            }
        }
    }

    /// <summary>
    /// Resolves an application/runtime/tool icon across:
    /// 1. Bundled Avalonia resource icons (Assets/Icons/&lt;slug&gt;.svg — consistent vector brand icons across Winget/ARP/MSIX/Store)
    /// 2. Windows System Icon (Registry DisplayIcon / InstallLocation .exe / MSIX AppxManifest logo — for installed Windows apps)
    /// 3. Portable cached SVGs in &lt;appDir&gt;\data\icons\&lt;slug&gt;.svg
    /// 4. Iconify API (icons.botsec.dev primary + public mirrors, saved to &lt;appDir&gt;\data\icons\&lt;slug&gt;.svg)
    /// 5. UniGetUI Icon Database URL (Devolutions/UniGetUI fallback, cached in &lt;appDir&gt;\data\icon_cache\)
    /// 6. Google Favicon Grabber (real non-blocklisted Homepage domain only, rejecting 16x16 default globe)
    /// 7. Default fallback icon (bundled fluent-color:apps-48)
    /// </summary>
    public async Task<Bitmap?> GetPackageIconAsync(
        string? manager,
        string? id,
        string? name,
        string? explicitUrl = null,
        CancellationToken ct = default,
        string? homepageUrl = null,
        bool allowSystemIcon = false)
    {
        var normMgr = (manager ?? string.Empty).Trim().ToLowerInvariant();
        var pkgKey = $"pkg:{normMgr}:{(id ?? string.Empty).Trim().ToLowerInvariant()}:{(name ?? string.Empty).Trim().ToLowerInvariant()}:sys{(allowSystemIcon ? 1 : 0)}";
        if (TryGetCacheEntry(pkgKey, out var cachedPkg) && cachedPkg is not null)
        {
            return cachedPkg;
        }

        var querySlugs = IconDatabaseService.ResolveIconifyQueryCandidates(manager, id, name);
        var slugs = IconDatabaseService.ResolveTheSvgSlugCandidates(manager, id, name);

        // 1. Curated bundled Assets/Icons/<slug>.svg first so all ID formats (Winget, ARP, MSIX, MS Store)
        // stay consistent and are never hijacked by cached generic/publisher SVGs.
        foreach (var slug in querySlugs.Concat(slugs).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var assetKey = $"asset:{slug}";
            if (TryGetCacheEntry(assetKey, out var cachedAsset))
            {
                if (cachedAsset is not null)
                {
                    SetCacheEntry(pkgKey, cachedAsset);
                    return cachedAsset;
                }
                continue;
            }

            var bmp = TryLoadBundledSvgAsset(slug);
            SetCacheEntry(assetKey, bmp);
            if (bmp is not null)
            {
                SetCacheEntry(pkgKey, bmp);
                return bmp;
            }
        }

        // 2. Windows System Icon (DisplayIcon / InstallLocation .exe / MSIX AppxManifest) for installed Windows apps
        if (allowSystemIcon &&
            string.Equals(PackageManagerHubService.NormalizeManager(manager), PackageManagerHubService.ManagerWinget, StringComparison.OrdinalIgnoreCase))
        {
            var sysBmp = await TryLoadSystemIconAsync(id, name, ct).ConfigureAwait(false);
            if (sysBmp is not null)
            {
                SetCacheEntry(pkgKey, sysBmp);
                return sysBmp;
            }
        }

        // 3. Portable disk SVG cache: <appDir>\data\icons\<slug>.svg
        foreach (var slug in querySlugs)
        {
            var safeSlug = IconDatabaseService.SanitizeIconCacheSlug(slug);
            if (string.IsNullOrEmpty(safeSlug)) continue;

            var localPath = Path.Combine(_svgCacheDir, $"{safeSlug}.svg");
            if (!File.Exists(localPath)) continue;

            var fileKey = $"svgdisk:{safeSlug}";
            if (TryGetCacheEntry(fileKey, out var cachedFile))
            {
                if (cachedFile is not null)
                {
                    SetCacheEntry(pkgKey, cachedFile);
                    return cachedFile;
                }
                continue;
            }

            var diskBmp = await Task.Run(() =>
            {
                try
                {
                    var bytes = File.ReadAllBytes(localPath);
                    return TryDecodeBitmap(bytes);
                }
                catch
                {
                    return null;
                }
            }, ct).ConfigureAwait(false);

            SetCacheEntry(fileKey, diskBmp);
            if (diskBmp is not null)
            {
                SetCacheEntry(pkgKey, diskBmp);
                return diskBmp;
            }
        }

        // 4. Primary online source: Iconify API (icons.botsec.dev + mirrors) -> saved to <appDir>\data\icons\<slug>.svg
        if (querySlugs.Count > 0)
        {
            var iconifyBmp = await FetchIconifyFallbackAsync(querySlugs, ct).ConfigureAwait(false);
            if (iconifyBmp is not null)
            {
                SetCacheEntry(pkgKey, iconifyBmp);
                return iconifyBmp;
            }
        }

        // 5. Fallback online source: Devolutions/UniGetUI Icon Database URL (remote PNG / ICO / SVG with portable disk cache)
        var targetUrl = !string.IsNullOrWhiteSpace(explicitUrl)
            ? explicitUrl
            : IconDatabaseService.Default.Lookup(manager, id, name).Icon;

        if (!string.IsNullOrWhiteSpace(targetUrl))
        {
            var remoteBmp = await GetBitmapAsync(targetUrl, ct).ConfigureAwait(false);
            if (remoteBmp is not null)
            {
                SetCacheEntry(pkgKey, remoteBmp);
                return remoteBmp;
            }
        }

        // 6. Google Favicon Grabber fallback (real package Homepage URL only, non-blocklisted domain, rejects 16x16 globe)
        var faviconUrl = IconDatabaseService.BuildGoogleFaviconUrl(homepageUrl, size: 64);
        if (!string.IsNullOrEmpty(faviconUrl))
        {
            var faviconBmp = await GetBitmapAsync(faviconUrl, ct, rejectSmallGlobe: true).ConfigureAwait(false);
            if (faviconBmp is not null)
            {
                SetCacheEntry(pkgKey, faviconBmp);
                return faviconBmp;
            }
        }

        // 7. Default fallback icon (bundled fluent-color:apps-48) when no specific icon exists.
        return GetDefaultAppIcon();
    }

    private async Task<Bitmap?> TryLoadSystemIconAsync(string? id, string? name, CancellationToken ct)
    {
        var catalog = _systemIconCatalog;
        if (ReferenceEquals(catalog, SystemIconCatalog.Empty))
        {
            return null;
        }

        var iconRef = await Task.Run(() => catalog.TryLocate(id, name), ct).ConfigureAwait(false);
        if (iconRef is null)
        {
            return null;
        }

        var sysKey = $"sysicon:{iconRef.FilePath.ToLowerInvariant()}|{iconRef.IconIndex}";
        if (TryGetCacheEntry(sysKey, out var cached))
        {
            return cached;
        }

        var extracted = await Task.Run(
            () => WindowsSystemIconExtractor.TryExtractBitmap(iconRef, TryDecodeBitmap),
            ct).ConfigureAwait(false);

        SetCacheEntry(sysKey, extracted);
        return extracted;
    }

    private bool IsIconifyCoolingDown() =>
        DateTime.UtcNow.Ticks < Volatile.Read(ref _iconifyRateLimitedUntilTicks);

    private void RecordIconifyNetworkOutcome(bool anyReachableHost, bool hitRateLimit)
    {
        if (anyReachableHost)
        {
            Interlocked.Exchange(ref _iconifyConsecutiveNetworkFailures, 0);
        }

        if (hitRateLimit)
        {
            Volatile.Write(ref _iconifyRateLimitedUntilTicks, DateTime.UtcNow.Add(IconifyCooldownDuration).Ticks);
            return;
        }

        if (!anyReachableHost)
        {
            // Aktifkan circuit breaker offline jika semua mirror Iconify gagal berturut-turut.
            var failures = Interlocked.Increment(ref _iconifyConsecutiveNetworkFailures);
            if (failures >= IconifyOfflineFailureThreshold)
            {
                Volatile.Write(ref _iconifyRateLimitedUntilTicks, DateTime.UtcNow.Add(IconifyCooldownDuration).Ticks);
            }
        }
    }

    private Task<Bitmap?> FetchIconifyFallbackAsync(IReadOnlyList<string> querySlugs, CancellationToken ct)
    {
        var primarySlug = IconDatabaseService.SanitizeIconCacheSlug(querySlugs[0]);
        if (string.IsNullOrEmpty(primarySlug))
        {
            return Task.FromResult<Bitmap?>(null);
        }

        var iconifyKey = $"iconify:{primarySlug}";
        if (TryGetCacheEntry(iconifyKey, out var cached))
        {
            return Task.FromResult(cached);
        }

        if (IsIconifyCoolingDown())
        {
            return Task.FromResult<Bitmap?>(null);
        }

        var sharedTask = _inFlight.GetOrAdd(iconifyKey, _ => FetchIconifyAndSaveSvgAsync(primarySlug, querySlugs));
        return ct.CanBeCanceled ? sharedTask.WaitAsync(ct) : sharedTask;
    }

    private async Task<Bitmap?> FetchIconifyAndSaveSvgAsync(string primarySlug, IReadOnlyList<string> querySlugs)
    {
        var iconifyKey = $"iconify:{primarySlug}";
        try
        {
            if (IsIconifyCoolingDown())
            {
                return null;
            }

            await _iconifyGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (TryGetCacheEntry(iconifyKey, out var cached))
                {
                    return cached;
                }
                if (IsIconifyCoolingDown())
                {
                    return null;
                }

                (string Prefix, string Name)? match = null;
                var anySearchSucceeded = false;

                // Pass 1: Fast direct batch lookup across primary brand sets (/{prefix}.json?icons=...)
                var directNames = IconDatabaseService.BuildIconifyDirectLookupNames(querySlugs);
                if (directNames.Count > 0)
                {
                    foreach (var prefix in IconDatabaseService.IconifyDirectLookupPrefixes)
                    {
                        if (IsIconifyCoolingDown())
                        {
                            return null;
                        }

                        var batchJson = await TryGetIconifyTextWithFailoverAsync(
                            host => IconDatabaseService.BuildIconifyBatchJsonUrl(host, prefix, directNames)).ConfigureAwait(false);
                        if (string.IsNullOrWhiteSpace(batchJson))
                        {
                            continue;
                        }

                        anySearchSucceeded = true;
                        var matchedName = IconDatabaseService.TrySelectMatchFromBatchJson(batchJson, directNames);
                        if (!string.IsNullOrEmpty(matchedName))
                        {
                            match = (prefix, matchedName);
                            break;
                        }
                    }
                }

                // Pass 2: Search category=Logos, then category=Programming, then unfiltered fallback
                // across up to 3 concise query candidates so brand icons are not crowded out by UI icon packs.
                if (match is null && !IsIconifyCoolingDown())
                {
                    string?[] searchPasses = [.. IconDatabaseService.IconifySearchCategories, null];

                    foreach (var category in searchPasses)
                    {
                        var maxQueries = category is null
                            ? Math.Min(querySlugs.Count, 2)
                            : Math.Min(querySlugs.Count, 3);

                        for (var i = 0; i < maxQueries; i++)
                        {
                            if (IsIconifyCoolingDown())
                            {
                                return null;
                            }

                            var query = querySlugs[i];
                            var searchJson = await TryGetIconifyTextWithFailoverAsync(
                                host => IconDatabaseService.BuildIconifySearchUrl(host, query, limit: 32, category: category)).ConfigureAwait(false);
                            if (string.IsNullOrWhiteSpace(searchJson))
                            {
                                continue;
                            }

                            anySearchSucceeded = true;
                            match = IconDatabaseService.TrySelectBestIconifyMatch(searchJson, querySlugs);
                            if (match is not null)
                            {
                                break;
                            }
                        }

                        if (match is not null)
                        {
                            break;
                        }
                    }
                }

                if (match is null)
                {
                    if (anySearchSucceeded)
                    {
                        // Confirmed no match in Iconify brand sets for these candidates.
                        SetCacheEntry(iconifyKey, null);
                    }
                    return null;
                }

                var svgBytes = await TryGetIconifyBytesWithFailoverAsync(
                    host => IconDatabaseService.BuildIconifySvgUrl(host, match.Value.Prefix, match.Value.Name)).ConfigureAwait(false);
                if (svgBytes is null || svgBytes.Length == 0 || svgBytes.Length > MaxIconBytes || !LooksLikeSvg(svgBytes))
                {
                    return null;
                }

                var bmp = TryDecodeSvgBytes(svgBytes);
                if (bmp is not null)
                {
                    // Prefer saving under the matched candidate slug when available so CamelCase IDs
                    // and display names share the same <appDir>\data\icons\<slug>.svg cache file.
                    var matchedClean = IconDatabaseService.SanitizeIconCacheSlug(match.Value.Name);
                    var saveSlug = !string.IsNullOrEmpty(matchedClean) &&
                                   querySlugs.Any(q => string.Equals(IconDatabaseService.SanitizeIconCacheSlug(q), matchedClean, StringComparison.OrdinalIgnoreCase))
                        ? matchedClean
                        : primarySlug;

                    string? tmpPath = null;
                    try
                    {
                        Directory.CreateDirectory(_svgCacheDir);
                        var targetSvgPath = Path.Combine(_svgCacheDir, $"{saveSlug}.svg");
                        tmpPath = $"{targetSvgPath}.tmp.{Guid.NewGuid():N}";
                        await File.WriteAllBytesAsync(tmpPath, svgBytes).ConfigureAwait(false);
                        File.Move(tmpPath, targetSvgPath, overwrite: true);
                    }
                    catch
                    {
                        // Bersihkan file sementara jika Move gagal (mis. terblokir AV atau folder read-only).
                        if (!string.IsNullOrEmpty(tmpPath))
                        {
                            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        }
                    }

                    SetCacheEntry($"svgdisk:{saveSlug}", bmp);
                    SetCacheEntry($"svgdisk:{primarySlug}", bmp);
                    SetCacheEntry(iconifyKey, bmp);
                }

                return bmp;
            }
            finally
            {
                _iconifyGate.Release();
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            _inFlight.TryRemove(iconifyKey, out _);
        }
    }

    private async Task<string?> TryGetIconifyTextWithFailoverAsync(Func<string, string> urlBuilder)
    {
        var hitRateLimit = false;
        var anyReachableHost = false;
        foreach (var host in IconDatabaseService.IconifyApiHosts)
        {
            var url = urlBuilder(host);
            if (string.IsNullOrEmpty(url)) continue;

            try
            {
                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    RecordIconifyNetworkOutcome(anyReachableHost: true, hitRateLimit: false);
                    return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
                if ((int)resp.StatusCode == 429)
                {
                    hitRateLimit = true;
                    continue;
                }
                if ((int)resp.StatusCode >= 500)
                {
                    continue;
                }
                anyReachableHost = true;
                RecordIconifyNetworkOutcome(anyReachableHost: true, hitRateLimit: false);
                return null;
            }
            catch
            {
                // Coba mirror Iconify berikutnya jika terjadi kegagalan jaringan sementara.
            }
        }

        RecordIconifyNetworkOutcome(anyReachableHost, hitRateLimit);
        return null;
    }

    private async Task<byte[]?> TryGetIconifyBytesWithFailoverAsync(Func<string, string> urlBuilder)
    {
        var hitRateLimit = false;
        var anyReachableHost = false;
        foreach (var host in IconDatabaseService.IconifyApiHosts)
        {
            var url = urlBuilder(host);
            if (string.IsNullOrEmpty(url)) continue;

            try
            {
                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    RecordIconifyNetworkOutcome(anyReachableHost: true, hitRateLimit: false);
                    if (resp.Content.Headers.ContentLength is > MaxIconBytes)
                    {
                        return null;
                    }
                    return await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                }
                if ((int)resp.StatusCode == 429)
                {
                    hitRateLimit = true;
                    continue;
                }
                if ((int)resp.StatusCode >= 500)
                {
                    continue;
                }
                anyReachableHost = true;
                RecordIconifyNetworkOutcome(anyReachableHost: true, hitRateLimit: false);
                return null;
            }
            catch
            {
                // Coba mirror Iconify berikutnya jika terjadi kegagalan jaringan sementara.
            }
        }

        RecordIconifyNetworkOutcome(anyReachableHost, hitRateLimit);
        return null;
    }

    public Task<Bitmap?> GetBitmapAsync(string? rawUrl, CancellationToken ct = default, bool rejectSmallGlobe = false)
    {
        var clean = NormalizeBitmapUrl(rawUrl);
        if (string.IsNullOrEmpty(clean))
        {
            return Task.FromResult<Bitmap?>(null);
        }

        if (TryGetCacheEntry(clean, out var cached))
        {
            return Task.FromResult(cached);
        }

        // Shared in-flight request runs independently of a single caller's cancellation token.
        var sharedTask = _inFlight.GetOrAdd(clean, url => FetchAndCacheAsync(url, rejectSmallGlobe));
        return ct.CanBeCanceled ? sharedTask.WaitAsync(ct) : sharedTask;
    }

    private async Task<Bitmap?> FetchAndCacheAsync(string url, bool rejectSmallGlobe)
    {
        try
        {
            var fileName = IconDatabaseService.ComputeCacheFileName(url);
            var diskPath = string.IsNullOrEmpty(fileName) ? string.Empty : Path.Combine(_cacheDir, fileName);

            if (!string.IsNullOrEmpty(diskPath) && File.Exists(diskPath))
            {
                try
                {
                    var diskBytes = await File.ReadAllBytesAsync(diskPath).ConfigureAwait(false);
                    var bmpFromDisk = TryDecodeBitmap(diskBytes);
                    if (bmpFromDisk is not null)
                    {
                        if (rejectSmallGlobe && IsSmallFaviconPlaceholder(bmpFromDisk))
                        {
                            bmpFromDisk.Dispose();
                            SetCacheEntry(url, null);
                            return null;
                        }
                        SetCacheEntry(url, bmpFromDisk);
                        return bmpFromDisk;
                    }
                }
                catch
                {
                    // Ignore corrupt or locked disk cache entry and re-fetch.
                }
            }

            await _fetchGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (TryGetCacheEntry(url, out var cached))
                {
                    return cached;
                }

                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    // Cache permanent 4xx (not 429/408) as negative; allow transient 5xx/429 to retry later.
                    var code = (int)resp.StatusCode;
                    if (code is >= 400 and < 500 && code is not (408 or 429))
                    {
                        SetCacheEntry(url, null);
                    }
                    return null;
                }

                var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
                if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
                {
                    SetCacheEntry(url, null);
                    return null;
                }

                if (resp.Content.Headers.ContentLength is > MaxIconBytes)
                {
                    SetCacheEntry(url, null);
                    return null;
                }

                var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if (bytes.Length == 0 || bytes.Length > MaxIconBytes)
                {
                    SetCacheEntry(url, null);
                    return null;
                }

                var bmp = TryDecodeBitmap(bytes);
                if (bmp is not null && rejectSmallGlobe && IsSmallFaviconPlaceholder(bmp))
                {
                    bmp.Dispose();
                    SetCacheEntry(url, null);
                    return null;
                }

                if (bmp is not null && !string.IsNullOrEmpty(diskPath))
                {
                    string? tmpPath = null;
                    try
                    {
                        Directory.CreateDirectory(_cacheDir);
                        tmpPath = $"{diskPath}.tmp.{Guid.NewGuid():N}";
                        await File.WriteAllBytesAsync(tmpPath, bytes).ConfigureAwait(false);
                        File.Move(tmpPath, diskPath, overwrite: true);
                    }
                    catch
                    {
                        // Bersihkan file sementara jika Move gagal.
                        if (!string.IsNullOrEmpty(tmpPath))
                        {
                            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        }
                    }
                }

                SetCacheEntry(url, bmp);
                return bmp;
            }
            finally
            {
                _fetchGate.Release();
            }
        }
        catch
        {
            // Do not permanently negative-cache transient network/timeout errors.
            return null;
        }
        finally
        {
            _inFlight.TryRemove(url, out _);
        }
    }

    // Google S2 Favicon API returns HTTP 200 with a 16x16 generic globe PNG when no favicon exists for a domain.
    private static bool IsSmallFaviconPlaceholder(Bitmap bmp) =>
        bmp.PixelSize.Width <= 16 && bmp.PixelSize.Height <= 16;

    private static Bitmap? TryLoadBundledSvgAsset(string slug)
    {
        try
        {
            var uri = new Uri($"avares://UniDevUI/Assets/Icons/{slug}.svg");
            if (!AssetLoader.Exists(uri))
            {
                return null;
            }

            using var stream = AssetLoader.Open(uri);
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return TryDecodeSvgBytes(ms.ToArray());
        }
        catch
        {
            return null;
        }
    }

    private static Bitmap? TryDecodeBitmap(byte[] bytes)
    {
        if (bytes.Length < 16)
        {
            return null;
        }

        if (LooksLikeSvg(bytes))
        {
            return TryDecodeSvgBytes(bytes);
        }

        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            return new Bitmap(ms);
        }
        catch
        {
            return null;
        }
    }

    private static bool LooksLikeSvg(ReadOnlySpan<byte> bytes)
    {
        var headLen = Math.Min(bytes.Length, 256);
        var head = Encoding.UTF8.GetString(bytes[..headLen]).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        return head.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) ||
               (head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) &&
                Encoding.UTF8.GetString(bytes[..Math.Min(bytes.Length, 512)]).Contains("<svg", StringComparison.OrdinalIgnoreCase));
    }

    private static Bitmap? TryDecodeSvgBytes(byte[] svgBytes, int targetSize = 64)
    {
        try
        {
            var rawText = Encoding.UTF8.GetString(svgBytes);
            var normalizedText = IconDatabaseService.NormalizeSvgForDarkTheme(rawText);
            var normalizedBytes = Encoding.UTF8.GetBytes(normalizedText);

            using var ms = new MemoryStream(normalizedBytes, writable: false);
            using var svg = new SKSvg();
            svg.Load(ms);
            var pic = svg.Picture;
            if (pic is null)
            {
                return null;
            }

            var bounds = pic.CullRect;
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return null;
            }

            using var skBitmap = new SKBitmap(targetSize, targetSize, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(skBitmap);
            canvas.Clear(SKColors.Transparent);

            const float pad = 2f;
            var avail = targetSize - (pad * 2f);
            var scale = Math.Min(avail / bounds.Width, avail / bounds.Height);
            var dx = (targetSize - (bounds.Width * scale)) / 2f - (bounds.Left * scale);
            var dy = (targetSize - (bounds.Height * scale)) / 2f - (bounds.Top * scale);

            canvas.Translate(dx, dy);
            canvas.Scale(scale);
            canvas.DrawPicture(pic);
            canvas.Flush();

            var hasVisiblePixel = false;
            var pixels = skBitmap.GetPixelSpan();
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] > 8)
                {
                    hasVisiblePixel = true;
                    break;
                }
            }
            if (!hasVisiblePixel)
            {
                return null;
            }

            using var img = SKImage.FromBitmap(skBitmap);
            using var encoded = img.Encode(SKEncodedImageFormat.Png, 100);
            if (encoded is null)
            {
                return null;
            }

            using var pngMs = new MemoryStream(encoded.ToArray(), writable: false);
            return new Bitmap(pngMs);
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeBitmapUrl(string? rawUrl)
    {
        var clean = (rawUrl ?? string.Empty).Trim();
        if (clean.StartsWith("//", StringComparison.Ordinal))
        {
            clean = "https:" + clean;
        }

        if (!clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return clean;
    }
}
