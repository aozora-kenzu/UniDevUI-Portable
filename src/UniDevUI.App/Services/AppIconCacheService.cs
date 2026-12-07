using System.Collections.Concurrent;
using System.Text;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using Svg.Skia;
using UniDevUI.Core.Services;

namespace UniDevUI.App.Services;

public sealed class AppIconCacheService
{
    private const int MaxIconBytes = 1024 * 1024;
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly ConcurrentDictionary<string, Bitmap?> _memCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _fetchGate = new(6, 6);
    private readonly string _cacheDir;

    public static AppIconCacheService Default { get; } = new();

    public AppIconCacheService(string? cacheDir = null)
    {
        if (!string.IsNullOrWhiteSpace(cacheDir))
        {
            _cacheDir = cacheDir;
        }
        else
        {
            var appDataDir = Path.GetDirectoryName(SettingsService.SettingsPath())
                             ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UniDevUI");
            _cacheDir = Path.Combine(appDataDir, "icon_cache");
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("UniDevUI/2.0 (App Icon Cache)");
        return client;
    }

    /// <summary>
    /// Resolves an application/runtime/tool icon across:
    /// 1. Bundled Avalonia resource icons (Assets/Icons/&lt;slug&gt;.svg)
    /// 2. Local D:\thesvg icon repository (dark.svg / default.svg, excluding *-browser)
    /// 3. UniGetUI Icon Database URL (explicit URL or IconDatabaseService.Default.Lookup)
    /// </summary>
    public async Task<Bitmap?> GetPackageIconAsync(
        string? manager,
        string? id,
        string? name,
        string? explicitUrl = null,
        CancellationToken ct = default)
    {
        var pkgKey = $"pkg:{(manager ?? string.Empty).Trim().ToLowerInvariant()}:{(id ?? string.Empty).Trim().ToLowerInvariant()}:{(name ?? string.Empty).Trim().ToLowerInvariant()}";
        if (_memCache.TryGetValue(pkgKey, out var cachedPkg) && cachedPkg is not null)
        {
            return cachedPkg;
        }

        // 1. Bundled Assets/Icons/<slug>.svg
        var slugs = IconDatabaseService.ResolveTheSvgSlugCandidates(manager, id, name);
        foreach (var slug in slugs)
        {
            var assetKey = $"asset:{slug}";
            if (_memCache.TryGetValue(assetKey, out var cachedAsset))
            {
                if (cachedAsset is not null)
                {
                    _memCache[pkgKey] = cachedAsset;
                    return cachedAsset;
                }
                continue;
            }

            var bmp = TryLoadBundledSvgAsset(slug);
            _memCache[assetKey] = bmp;
            if (bmp is not null)
            {
                _memCache[pkgKey] = bmp;
                return bmp;
            }
        }

        // 2. Local D:\thesvg\public\icons repository
        var localSvgPath = await Task.Run(
            () => IconDatabaseService.FindTheSvgIconPath(IconDatabaseService.DefaultTheSvgIconsDir, manager, id, name),
            ct).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(localSvgPath))
        {
            var fileKey = $"file:{localSvgPath}";
            if (_memCache.TryGetValue(fileKey, out var cachedFile))
            {
                if (cachedFile is not null)
                {
                    _memCache[pkgKey] = cachedFile;
                    return cachedFile;
                }
            }
            else
            {
                var fileBmp = await Task.Run(() =>
                {
                    try
                    {
                        var bytes = File.ReadAllBytes(localSvgPath);
                        return TryDecodeBitmap(bytes);
                    }
                    catch
                    {
                        return null;
                    }
                }, ct).ConfigureAwait(false);

                _memCache[fileKey] = fileBmp;
                if (fileBmp is not null)
                {
                    _memCache[pkgKey] = fileBmp;
                    return fileBmp;
                }
            }
        }

        // 3. UniGetUI Icon Database URL (remote PNG / ICO / SVG with disk cache)
        var targetUrl = !string.IsNullOrWhiteSpace(explicitUrl)
            ? explicitUrl
            : IconDatabaseService.Default.Lookup(manager, id, name).Icon;

        if (!string.IsNullOrWhiteSpace(targetUrl))
        {
            var remoteBmp = await GetBitmapAsync(targetUrl, ct).ConfigureAwait(false);
            if (remoteBmp is not null)
            {
                _memCache[pkgKey] = remoteBmp;
                return remoteBmp;
            }
        }

        return null;
    }

    public Task<Bitmap?> GetBitmapAsync(string? rawUrl, CancellationToken ct = default)
    {
        var clean = NormalizeBitmapUrl(rawUrl);
        if (string.IsNullOrEmpty(clean))
        {
            return Task.FromResult<Bitmap?>(null);
        }

        if (_memCache.TryGetValue(clean, out var cached))
        {
            return Task.FromResult(cached);
        }

        return _inFlight.GetOrAdd(clean, url => FetchAndCacheAsync(url, ct));
    }

    private async Task<Bitmap?> FetchAndCacheAsync(string url, CancellationToken ct)
    {
        try
        {
            var fileName = IconDatabaseService.ComputeCacheFileName(url);
            var diskPath = string.IsNullOrEmpty(fileName) ? string.Empty : Path.Combine(_cacheDir, fileName);

            if (!string.IsNullOrEmpty(diskPath) && File.Exists(diskPath))
            {
                try
                {
                    var diskBytes = await File.ReadAllBytesAsync(diskPath, ct).ConfigureAwait(false);
                    var bmpFromDisk = TryDecodeBitmap(diskBytes);
                    if (bmpFromDisk is not null)
                    {
                        _memCache[url] = bmpFromDisk;
                        return bmpFromDisk;
                    }
                }
                catch
                {
                    // Ignore corrupt or locked disk cache entry and re-fetch.
                }
            }

            await _fetchGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_memCache.TryGetValue(url, out var cached))
                {
                    return cached;
                }

                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    _memCache[url] = null;
                    return null;
                }

                var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
                if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
                {
                    _memCache[url] = null;
                    return null;
                }

                if (resp.Content.Headers.ContentLength is > MaxIconBytes)
                {
                    _memCache[url] = null;
                    return null;
                }

                var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (bytes.Length == 0 || bytes.Length > MaxIconBytes)
                {
                    _memCache[url] = null;
                    return null;
                }

                var bmp = TryDecodeBitmap(bytes);
                if (bmp is not null && !string.IsNullOrEmpty(diskPath))
                {
                    try
                    {
                        Directory.CreateDirectory(_cacheDir);
                        var tmpPath = diskPath + ".tmp";
                        await File.WriteAllBytesAsync(tmpPath, bytes, ct).ConfigureAwait(false);
                        File.Move(tmpPath, diskPath, overwrite: true);
                    }
                    catch
                    {
                        // Non-fatal if cache write fails.
                    }
                }

                _memCache[url] = bmp;
                return bmp;
            }
            finally
            {
                _fetchGate.Release();
            }
        }
        catch
        {
            _memCache.TryAdd(url, null);
            return null;
        }
        finally
        {
            _inFlight.TryRemove(url, out _);
        }
    }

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
            var svg = new SKSvg();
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
