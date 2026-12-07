using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace UniDevUI.Core.Services;

public static class SizeProbeService
{
    private static readonly HttpClient SizeClient = CreateClient();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private static HttpClient CreateClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(6),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("UniDevUI/2.0");
        return client;
    }

    public static string DefaultSizeCachePath()
    {
        var dir = Path.GetDirectoryName(SettingsService.SettingsPath())
                  ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UniDevUI");
        return Path.Combine(dir, "size_cache.json");
    }

    public static async Task<long> ProbeUrlSizeAsync(string? rawUrl, CancellationToken ct = default)
    {
        var u = (rawUrl ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(u) ||
            (!u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
             !u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
        {
            return 0;
        }

        using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        reqCts.CancelAfter(TimeSpan.FromSeconds(6));

        try
        {
            using var headReq = new HttpRequestMessage(HttpMethod.Head, u);
            using var headResp = await SizeClient.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, reqCts.Token).ConfigureAwait(false);
            if (headResp.IsSuccessStatusCode && headResp.Content.Headers.ContentLength is long len && len > 0)
            {
                return len;
            }
        }
        catch
        {
            // Fallback to Range GET below.
        }

        try
        {
            using var getReq = new HttpRequestMessage(HttpMethod.Get, u);
            getReq.Headers.Range = new RangeHeaderValue(0, 0);
            using var getResp = await SizeClient.SendAsync(getReq, HttpCompletionOption.ResponseHeadersRead, reqCts.Token).ConfigureAwait(false);
            if (getResp.StatusCode == HttpStatusCode.PartialContent &&
                getResp.Content.Headers.TryGetValues("Content-Range", out var rangeValues))
            {
                foreach (var val in rangeValues)
                {
                    var total = ParseContentRangeTotal(val);
                    if (total > 0)
                    {
                        return total;
                    }
                }
            }
            if (getResp.IsSuccessStatusCode && getResp.Content.Headers.ContentLength is long len && len > 0)
            {
                return len;
            }
        }
        catch
        {
            // Ignore transient probe errors.
        }

        return 0;
    }

    public static long ParseContentRangeTotal(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return 0;
        }
        var slashIdx = header.LastIndexOf('/');
        if (slashIdx < 0 || slashIdx + 1 >= header.Length)
        {
            return 0;
        }
        var totalStr = header[(slashIdx + 1)..].Trim();
        if (string.IsNullOrEmpty(totalStr) || totalStr == "*")
        {
            return 0;
        }
        return long.TryParse(totalStr, out var total) && total > 0 ? total : 0;
    }

    public static async Task<Dictionary<string, long>> ProbeMissingSizesAsync(
        IEnumerable<string> urls,
        IReadOnlyDictionary<string, long>? existing,
        CancellationToken ct = default)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var todo = new List<string>();
        foreach (var raw in urls)
        {
            var trimmed = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed) || !seen.Add(trimmed))
            {
                continue;
            }
            if (existing is not null && existing.TryGetValue(trimmed, out var cached) && cached > 0)
            {
                continue;
            }
            todo.Add(trimmed);
        }

        if (todo.Count == 0)
        {
            return [];
        }

        var discovered = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
        using var sem = new SemaphoreSlim(6);

        var tasks = todo.Select(async targetUrl =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var sz = await ProbeUrlSizeAsync(targetUrl, ct).ConfigureAwait(false);
                if (sz > 0)
                {
                    discovered[targetUrl] = sz;
                }
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return new Dictionary<string, long>(discovered, StringComparer.Ordinal);
    }

    public static Dictionary<string, long> LoadSizeCache(string? cachePath)
    {
        var output = new Dictionary<string, long>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(cachePath) || !File.Exists(cachePath))
        {
            return output;
        }
        try
        {
            var raw = File.ReadAllText(cachePath);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, long>>(raw);
            if (parsed is not null)
            {
                foreach (var kv in parsed)
                {
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0)
                    {
                        output[kv.Key] = kv.Value;
                    }
                }
            }
        }
        catch
        {
            AtomicFileService.PreserveCorruptFile(cachePath);
        }
        return output;
    }

    public static void SaveSizeCache(string? cachePath, IDictionary<string, long>? sizes)
    {
        if (string.IsNullOrWhiteSpace(cachePath) || sizes is null || sizes.Count == 0)
        {
            return;
        }
        var dir = Path.GetDirectoryName(cachePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var toWrite = new Dictionary<string, long>(Math.Min(500, sizes.Count), StringComparer.Ordinal);
        foreach (var kv in sizes)
        {
            if (string.IsNullOrEmpty(kv.Key) || kv.Value <= 0)
            {
                continue;
            }
            toWrite[kv.Key] = kv.Value;
            if (toWrite.Count >= 500)
            {
                break;
            }
        }

        var json = JsonSerializer.Serialize(toWrite, JsonOptions);
        AtomicFileService.WriteAllTextAtomic(cachePath, json);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var idx = 0;
        while (value >= 1024.0 && idx < units.Length - 1)
        {
            value /= 1024.0;
            idx++;
        }
        return idx == 0 ? $"{bytes} B" : $"{value:0.0} {units[idx]}";
    }
}
