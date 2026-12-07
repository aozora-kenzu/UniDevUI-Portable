using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static partial class LtsUpdaterService
{
    private static readonly HttpClient SharedClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("UniDevUI/2.0 (LTS Updater)");
        return client;
    }

    [GeneratedRegex(@"^MinGit-([0-9.]+)-64-bit\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex MinGitAssetRegex();

    [GeneratedRegex(@"^pocketbase_.*_windows_amd64\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex PocketBaseAssetRegex();

    [GeneratedRegex(@"^cmake-.*-windows-x86_64\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex CMakeAssetRegex();

    [GeneratedRegex(@"^winlibs-x86_64-posix-seh-gcc-([0-9.]+).*ucrt.*\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex WinLibsAssetRegex();

    [GeneratedRegex(@"^PRODUCT,([^,]+),([0-9]+/sqlite-tools-win-x64-[^,\r\n]+\.zip),", RegexOptions.Multiline)]
    private static partial Regex SqliteProductRegex();

    [GeneratedRegex(@"^cpython-(\d+\.\d+\.\d+)\+[^-]+-x86_64-pc-windows-msvc-install_only_stripped\.tar\.gz$")]
    private static partial Regex PythonStandaloneRegex();

    [GeneratedRegex(@"^url\s*=\s*""([^""]+)""", RegexOptions.Multiline)]
    private static partial Regex RustUrlRegex();

    [GeneratedRegex(@"rust-([0-9]+\.[0-9]+\.[0-9]+)-")]
    private static partial Regex RustVersionRegex();

    public static async Task<List<VersionEntry>> FetchLatestVersionsAsync(string? provider, CancellationToken ct = default)
    {
        var key = (provider ?? string.Empty).Trim().ToLowerInvariant();
        return key switch
        {
            "nodejs" => await FetchNodeLtsAsync(ct).ConfigureAwait(false),
            "php" => await FetchPhpReleasesAsync(ct).ConfigureAwait(false),
            "composer" => await FetchComposerAsync(ct).ConfigureAwait(false),
            "go" => await FetchGoReleasesAsync(ct).ConfigureAwait(false),
            "git" => await FetchGitLatestAsync(ct).ConfigureAwait(false),
            "pocketbase" => await FetchGitHubZipReleaseAsync("pocketbase/pocketbase", PocketBaseAssetRegex(), ct).ConfigureAwait(false),
            "sqlite" => await FetchSqliteLatestAsync(ct).ConfigureAwait(false),
            "python" => await FetchPythonStandaloneAsync(ct).ConfigureAwait(false),
            "dotnet" => await FetchDotnetLtsAsync(ct).ConfigureAwait(false),
            "rust-msvc" => await FetchRustStableAsync("x86_64-pc-windows-msvc", ct).ConfigureAwait(false),
            "rust-gnu" => await FetchRustStableAsync("x86_64-pc-windows-gnu", ct).ConfigureAwait(false),
            "winlibs" => await FetchWinLibsLatestAsync(ct).ConfigureAwait(false),
            "cmake" => await FetchGitHubZipReleaseAsync("Kitware/CMake", CMakeAssetRegex(), ct).ConfigureAwait(false),
            "7zip" => await Fetch7ZipLatestAsync(ct).ConfigureAwait(false),
            "manual" or "" => [],
            _ => throw new NotSupportedException($"Provider LTS tidak dikenal: {provider}"),
        };
    }

    public static async Task<Dictionary<string, List<VersionEntry>>> FetchAllUpdatesAsync(
        IEnumerable<AppPackage> packages,
        int maxConcurrency,
        BiLogger? log,
        CancellationToken ct = default)
    {
        var list = packages.ToList();
        var results = new ConcurrentDictionary<string, List<VersionEntry>>(StringComparer.OrdinalIgnoreCase);
        using var sem = new SemaphoreSlim(Math.Max(1, maxConcurrency));

        var tasks = list.Select(async pkg =>
        {
            if (string.IsNullOrWhiteSpace(pkg.LtsProvider) ||
                string.Equals(pkg.LtsProvider, "manual", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var entries = await FetchLatestVersionsAsync(pkg.LtsProvider, ct).ConfigureAwait(false);
                if (entries.Count > 0)
                {
                    results[pkg.Id] = entries;
                    log?.Invoke("OK",
                        $"[{pkg.Id}] fetched {entries.Count} LTS/stable version(s) (latest: v{entries[0].Version}).",
                        $"[{pkg.Id}] mengambil {entries.Count} versi LTS/stabil (terbaru: v{entries[0].Version}).");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log?.Invoke("WARN",
                    $"[{pkg.Id}] failed checking {pkg.LtsProvider}: {ex.Message}",
                    $"[{pkg.Id}] gagal memeriksa {pkg.LtsProvider}: {ex.Message}");
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return new Dictionary<string, List<VersionEntry>>(results, StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<List<VersionEntry>> FetchNodeLtsAsync(CancellationToken ct)
    {
        var json = await GetTextAsync("https://nodejs.org/dist/index.json", ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);

        var seenMajor = new HashSet<string>(StringComparer.Ordinal);
        var outList = new List<VersionEntry>();

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("lts", out var ltsProp) ||
                ltsProp.ValueKind is JsonValueKind.Null or JsonValueKind.False)
            {
                continue;
            }
            if (!item.TryGetProperty("files", out var filesProp) || filesProp.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var hasWinZip = filesProp.EnumerateArray().Any(f => string.Equals(f.GetString(), "win-x64-zip", StringComparison.Ordinal));
            if (!hasWinZip)
            {
                continue;
            }

            if (!item.TryGetProperty("version", out var verProp))
            {
                continue;
            }
            var rawVer = verProp.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawVer))
            {
                continue;
            }
            var ver = rawVer.TrimStart('v', 'V');
            var major = ver.Split('.')[0];
            if (!seenMajor.Add(major))
            {
                continue;
            }

            outList.Add(new VersionEntry(ver, $"https://nodejs.org/dist/{rawVer}/node-{rawVer}-win-x64.zip"));
            if (outList.Count >= 4)
            {
                break;
            }
        }

        if (outList.Count == 0)
        {
            throw new InvalidOperationException("Tidak menemukan versi Node.js LTS.");
        }
        return outList;
    }

    private static async Task<List<VersionEntry>> FetchPhpReleasesAsync(CancellationToken ct)
    {
        var json = await GetTextAsync("https://windows.php.net/downloads/releases/releases.json", ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);

        var candidates = new List<(string Version, string Url)>();
        foreach (var branchProp in doc.RootElement.EnumerateObject())
        {
            if (branchProp.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (!branchProp.Value.TryGetProperty("version", out var verProp))
            {
                continue;
            }
            var fullVer = verProp.GetString() ?? string.Empty;
            if (string.IsNullOrEmpty(fullVer))
            {
                continue;
            }

            string bestKey = string.Empty;
            string zipPath = string.Empty;
            foreach (var buildProp in branchProp.Value.EnumerateObject())
            {
                if (!buildProp.Name.StartsWith("nts-", StringComparison.OrdinalIgnoreCase) ||
                    !buildProp.Name.Contains("x64", StringComparison.OrdinalIgnoreCase) ||
                    buildProp.Name.Contains("debug", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (buildProp.Value.ValueKind != JsonValueKind.Object ||
                    !buildProp.Value.TryGetProperty("zip", out var zipObj) ||
                    !zipObj.TryGetProperty("path", out var pathProp))
                {
                    continue;
                }
                var candPath = pathProp.GetString() ?? string.Empty;
                if (string.IsNullOrEmpty(candPath))
                {
                    continue;
                }
                if (string.CompareOrdinal(buildProp.Name, bestKey) > 0)
                {
                    bestKey = buildProp.Name;
                    zipPath = candPath;
                }
            }

            if (!string.IsNullOrEmpty(zipPath))
            {
                candidates.Add((fullVer, "https://windows.php.net/downloads/releases/" + zipPath.TrimStart('/')));
            }
        }

        candidates.Sort((a, b) => CompareVersionDesc(a.Version, b.Version));
        if (candidates.Count > 4)
        {
            candidates.RemoveRange(4, candidates.Count - 4);
        }
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException("Tidak menemukan arsip PHP NTS x64.");
        }
        return candidates.Select(c => new VersionEntry(c.Version, c.Url)).ToList();
    }

    private static async Task<List<VersionEntry>> FetchComposerAsync(CancellationToken ct)
    {
        var json = await GetTextAsync("https://getcomposer.org/versions", ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);

        var outList = new List<VersionEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (doc.RootElement.TryGetProperty("stable", out var stableProp) && stableProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in stableProp.EnumerateArray())
            {
                var ver = item.TryGetProperty("version", out var vp) ? vp.GetString() ?? string.Empty : string.Empty;
                var path = item.TryGetProperty("path", out var pp) ? pp.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrEmpty(ver) || string.IsNullOrEmpty(path) || !seen.Add(ver))
                {
                    continue;
                }
                outList.Add(new VersionEntry(ver, "https://getcomposer.org" + path));
            }
        }

        if (outList.Count == 0)
        {
            throw new InvalidOperationException("Tidak menemukan versi Composer stabil.");
        }
        return outList;
    }

    private static async Task<List<VersionEntry>> FetchGoReleasesAsync(CancellationToken ct)
    {
        var json = await GetTextAsync("https://go.dev/dl/?mode=json", ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);

        var outList = new List<VersionEntry>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("stable", out var stableProp) || !stableProp.GetBoolean())
            {
                continue;
            }
            var rawVer = item.TryGetProperty("version", out var vp) ? vp.GetString() ?? string.Empty : string.Empty;
            if (!item.TryGetProperty("files", out var filesProp) || filesProp.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var f in filesProp.EnumerateArray())
            {
                var os = f.TryGetProperty("os", out var op) ? op.GetString() : null;
                var arch = f.TryGetProperty("arch", out var ap) ? ap.GetString() : null;
                var kind = f.TryGetProperty("kind", out var kp) ? kp.GetString() : null;
                var filename = f.TryGetProperty("filename", out var fp) ? fp.GetString() ?? string.Empty : string.Empty;

                if (os == "windows" && arch == "amd64" && kind == "archive" &&
                    filename.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    var ver = rawVer.StartsWith("go", StringComparison.OrdinalIgnoreCase) ? rawVer[2..] : rawVer;
                    outList.Add(new VersionEntry(ver, "https://go.dev/dl/" + filename));
                    break;
                }
            }
        }

        if (outList.Count == 0)
        {
            throw new InvalidOperationException("Tidak menemukan arsip Go Windows amd64.");
        }
        return outList;
    }

    private static async Task<List<VersionEntry>> FetchGitLatestAsync(CancellationToken ct)
    {
        var (tagName, assets) = await FetchGitHubLatestReleaseAsync("git-for-windows/git", ct).ConfigureAwait(false);
        foreach (var asset in assets)
        {
            var m = MinGitAssetRegex().Match(asset.Name);
            if (m.Success)
            {
                return [new VersionEntry(m.Groups[1].Value, asset.BrowserDownloadUrl)];
            }
        }
        throw new InvalidOperationException($"Asset MinGit 64-bit zip tidak ditemukan di rilis {tagName}.");
    }

    private static async Task<List<VersionEntry>> FetchDotnetLtsAsync(CancellationToken ct)
    {
        var json = await GetTextAsync("https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/releases-index.json", ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);

        var outList = new List<VersionEntry>();
        if (!doc.RootElement.TryGetProperty("releases-index", out var channels) || channels.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Format releases-index.json tidak valid.");
        }

        foreach (var ch in channels.EnumerateArray())
        {
            var relType = ch.TryGetProperty("release-type", out var rtp) ? rtp.GetString() : null;
            var supportPhase = ch.TryGetProperty("support-phase", out var spp) ? spp.GetString() : null;
            var releasesUrl = ch.TryGetProperty("releases.json", out var rjp) ? rjp.GetString() : null;

            if (!string.Equals(relType, "lts", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(supportPhase, "active", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(releasesUrl))
            {
                continue;
            }

            try
            {
                var relJson = await GetTextAsync(releasesUrl, ct).ConfigureAwait(false);
                using var relDoc = JsonDocument.Parse(relJson);
                if (!relDoc.RootElement.TryGetProperty("releases", out var relArr) ||
                    relArr.ValueKind != JsonValueKind.Array ||
                    relArr.GetArrayLength() == 0)
                {
                    continue;
                }

                var latest = relArr[0];
                if (!latest.TryGetProperty("sdk", out var sdk))
                {
                    continue;
                }
                var sdkVer = sdk.TryGetProperty("version", out var svp) ? svp.GetString() ?? string.Empty : string.Empty;
                if (!sdk.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var f in files.EnumerateArray())
                {
                    var rid = f.TryGetProperty("rid", out var rp) ? rp.GetString() : null;
                    var name = f.TryGetProperty("name", out var np) ? np.GetString() ?? string.Empty : string.Empty;
                    var url = f.TryGetProperty("url", out var up) ? up.GetString() ?? string.Empty : string.Empty;

                    if (rid == "win-x64" && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(url))
                    {
                        outList.Add(new VersionEntry(sdkVer, url));
                        break;
                    }
                }
            }
            catch
            {
                // Continue checking remaining LTS channels.
            }
        }

        if (outList.Count == 0)
        {
            throw new InvalidOperationException("Tidak menemukan channel .NET SDK LTS aktif.");
        }
        return outList;
    }

    private static async Task<List<VersionEntry>> FetchRustStableAsync(string targetTriple, CancellationToken ct)
    {
        var body = await GetTextAsync("https://static.rust-lang.org/dist/channel-rust-stable.toml", ct).ConfigureAwait(false);
        var sectionHeader = $"[pkg.rust.target.{targetTriple}]";
        var idx = body.IndexOf(sectionHeader, StringComparison.Ordinal);
        if (idx < 0)
        {
            throw new InvalidOperationException($"Section {targetTriple} tidak ditemukan di manifest Rust.");
        }

        var sub = body[idx..];
        var nextSec = sub.IndexOf("\n[", sectionHeader.Length, StringComparison.Ordinal);
        if (nextSec >= 0)
        {
            sub = sub[..nextSec];
        }

        var m = RustUrlRegex().Match(sub);
        if (!m.Success)
        {
            throw new InvalidOperationException($"URL arsip Rust {targetTriple} tidak ditemukan.");
        }
        var tarUrl = m.Groups[1].Value;
        var vm = RustVersionRegex().Match(tarUrl);
        var ver = vm.Success ? vm.Groups[1].Value : "stable";
        return [new VersionEntry(ver, tarUrl)];
    }

    private static async Task<List<VersionEntry>> FetchWinLibsLatestAsync(CancellationToken ct)
    {
        var (tagName, assets) = await FetchGitHubLatestReleaseAsync("brechtsanders/winlibs_mingw", ct).ConfigureAwait(false);
        foreach (var asset in assets)
        {
            var m = WinLibsAssetRegex().Match(asset.Name);
            if (m.Success)
            {
                return [new VersionEntry(m.Groups[1].Value, asset.BrowserDownloadUrl)];
            }
        }
        throw new InvalidOperationException($"Asset WinLibs x86_64 UCRT zip tidak ditemukan di {tagName}.");
    }

    private static async Task<List<VersionEntry>> Fetch7ZipLatestAsync(CancellationToken ct)
    {
        var (tagName, assets) = await FetchGitHubLatestReleaseAsync("ip7z/7zip", ct).ConfigureAwait(false);
        foreach (var asset in assets)
        {
            if (string.Equals(asset.Name, "7zr.exe", StringComparison.OrdinalIgnoreCase))
            {
                return [new VersionEntry(tagName.TrimStart('v', 'V'), asset.BrowserDownloadUrl)];
            }
        }
        throw new InvalidOperationException($"Asset 7zr.exe tidak ditemukan di rilis {tagName}.");
    }

    private static async Task<List<VersionEntry>> FetchSqliteLatestAsync(CancellationToken ct)
    {
        var html = await GetTextAsync("https://sqlite.org/download.html", ct).ConfigureAwait(false);
        var m = SqliteProductRegex().Match(html);
        if (!m.Success)
        {
            throw new InvalidOperationException("Entri sqlite-tools-win-x64 tidak ditemukan di sqlite.org/download.html.");
        }
        var ver = m.Groups[1].Value.Trim();
        var relPath = m.Groups[2].Value.Trim().TrimStart('/');
        return [new VersionEntry(ver, "https://sqlite.org/" + relPath)];
    }

    private static async Task<List<VersionEntry>> FetchPythonStandaloneAsync(CancellationToken ct)
    {
        var (tagName, assets) = await FetchGitHubLatestReleaseAsync("astral-sh/python-build-standalone", ct).ConfigureAwait(false);
        var byMinor = new Dictionary<string, VersionEntry>(StringComparer.Ordinal);

        foreach (var asset in assets)
        {
            var m = PythonStandaloneRegex().Match(asset.Name);
            if (!m.Success)
            {
                continue;
            }
            var ver = m.Groups[1].Value;
            var parts = ver.Split('.');
            if (parts.Length < 2)
            {
                continue;
            }
            var minorKey = $"{parts[0]}.{parts[1]}";
            if (!byMinor.TryGetValue(minorKey, out var existing) || CompareVersionDesc(ver, existing.Version) < 0)
            {
                byMinor[minorKey] = new VersionEntry(ver, asset.BrowserDownloadUrl);
            }
        }

        var outList = byMinor.Values.ToList();
        outList.Sort((a, b) => CompareVersionDesc(a.Version, b.Version));
        if (outList.Count > 4)
        {
            outList.RemoveRange(4, outList.Count - 4);
        }
        if (outList.Count == 0)
        {
            throw new InvalidOperationException($"Tidak menemukan aset Windows x64 install_only_stripped di rilis {tagName}.");
        }
        return outList;
    }

    private static async Task<List<VersionEntry>> FetchGitHubZipReleaseAsync(string repo, Regex pattern, CancellationToken ct)
    {
        var (tagName, assets) = await FetchGitHubLatestReleaseAsync(repo, ct).ConfigureAwait(false);
        foreach (var asset in assets)
        {
            if (pattern.IsMatch(asset.Name))
            {
                return [new VersionEntry(tagName.TrimStart('v', 'V'), asset.BrowserDownloadUrl)];
            }
        }
        throw new InvalidOperationException($"Asset cocok tidak ditemukan di {repo} ({tagName}).");
    }

    private static async Task<(string TagName, List<(string Name, string BrowserDownloadUrl)> Assets)> FetchGitHubLatestReleaseAsync(
        string repo,
        CancellationToken ct)
    {
        var json = await GetTextAsync($"https://api.github.com/repos/{repo}/releases/latest", ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);

        var tagName = doc.RootElement.TryGetProperty("tag_name", out var tp) ? tp.GetString() ?? string.Empty : string.Empty;
        var assets = new List<(string Name, string BrowserDownloadUrl)>();
        if (doc.RootElement.TryGetProperty("assets", out var ap) && ap.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in ap.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var np) ? np.GetString() ?? string.Empty : string.Empty;
                var url = a.TryGetProperty("browser_download_url", out var up) ? up.GetString() ?? string.Empty : string.Empty;
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url))
                {
                    assets.Add((name, url));
                }
            }
        }
        return (tagName, assets);
    }

    private static async Task<string> GetTextAsync(string url, CancellationToken ct)
    {
        using var resp = await SharedClient.GetAsync(url, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var code = (int)resp.StatusCode;
            if (code is 403 or 429)
            {
                var retryAfter = resp.Headers.TryGetValues("Retry-After", out var raVals) ? raVals.FirstOrDefault() : null;
                var rateReset = resp.Headers.TryGetValues("X-RateLimit-Reset", out var rlVals) ? rlVals.FirstOrDefault() : null;
                var hint = !string.IsNullOrWhiteSpace(retryAfter)
                    ? $"retry after {retryAfter}s"
                    : (!string.IsNullOrWhiteSpace(rateReset) ? $"rate limit reset={rateReset}" : "rate limit exceeded");
                throw new HttpRequestException($"HTTP {code} ({hint}) dari {url}");
            }
            throw new HttpRequestException($"HTTP {code} dari {url}");
        }
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    private static int CompareVersionDesc(string a, string b)
    {
        var pa = a.Split('.');
        var pb = b.Split('.');
        var maxLen = Math.Max(pa.Length, pb.Length);
        for (var i = 0; i < maxLen; i++)
        {
            var va = i < pa.Length && int.TryParse(pa[i], out var na) ? na : 0;
            var vb = i < pb.Length && int.TryParse(pb[i], out var nb) ? nb : 0;
            if (va != vb)
            {
                return vb.CompareTo(va);
            }
        }
        return string.Compare(b, a, StringComparison.Ordinal);
    }
}
