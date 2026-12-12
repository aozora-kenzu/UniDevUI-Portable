using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public sealed class IconDatabaseService
{
    public const string IconDatabaseUrl =
        "https://github.com/Devolutions/UniGetUI/raw/refs/heads/main/WebBasedData/screenshot-database-v2.json";
    public const string DefaultTheSvgIconsDir = @"D:\icons\thesvg\public\icons";

    public static readonly string[] IconifyApiHosts =
    [
        "https://icons.botsec.dev",
        "https://api.iconify.design",
        "https://api.simplesvg.com",
        "https://api.unisvg.com",
    ];

    public static readonly string[] IconifyDirectLookupPrefixes =
    [
        "thesvg-color",
        "selfhst",
        "logos",
        "devicon",
        "simple-icons",
    ];

    public static readonly string[] IconifySearchCategories =
    [
        "Logos",
        "Programming",
    ];

    private const int ColorfulBrandPrefixCount = 11;

    public static readonly string[] IconifyBrandPrefixes =
    [
        // Colorful (palette: true) brand & programming sets
        "thesvg-color",
        "selfhst",
        "logos",
        "devicon",
        "skill-icons",
        "vscode-icons",
        "material-icon-theme",
        "catppuccin",
        "unjs",
        "gcp",
        "k8s",
        // Monochrome (palette: false) brand & programming sets
        "thesvg",
        "simple-icons",
        "cbi",
        "streamline-logos",
        "cib",
        "fa7-brands",
        "fa6-brands",
        "bxl",
        "devicon-plain",
        "file-icons",
        "arcticons",
    ];

    private static readonly HashSet<string> GenericIconTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "cli", "app", "apps", "core", "sdk", "tool", "tools", "desktop", "client", "server",
        "installer", "setup", "portable", "runtime", "x64", "x86", "arm64", "win", "windows",
        "install", "only", "premium", "pro", "standard", "community", "enterprise", "free",
        "edition", "lts", "stable", "beta", "nightly", "canary", "insiders", "preview", "esr",
        "release", "service", "helper", "updater", "maintenance", "driver", "drivers", "control",
        "audio", "video", "extension", "extensions", "redistributable", "compatibility", "database",
        "software", "inc", "corp", "llc", "ltd", "foundation", "project", "official", "machine", "user",
    };

    private static readonly HashSet<string> KnownPublisherTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "mozilla", "microsoft", "google", "adobe", "oracle", "intel", "amd", "nvidia", "realtek",
        "lenovo", "dell", "asus", "acer", "apple", "meta", "amazon", "ibm", "cisco", "autodesk",
        "corel", "jetbrains", "videolan", "anthropic", "premiumsoft", "emurasoft", "skillbrains",
        "rarlab", "canonical", "devolutions", "denoland", "lengockhoa", "stirlingtools", "zedindustries",
        "m2team", "document", "the", "openjs", "golang", "kitware", "rustlang", "astral", "oven",
    };

    private static readonly Dictionary<string, string[]> TheSvgKnownMappings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["node"] = ["nodejs"],
        ["nodejs"] = ["nodejs"],
        ["openjs.nodejs"] = ["nodejs"],
        ["openjs.nodejs.lts"] = ["nodejs"],
        ["php"] = ["php"],
        ["composer"] = ["composer"],
        ["composer.composer"] = ["composer"],
        ["go"] = ["go"],
        ["golang.go"] = ["go"],
        ["git"] = ["git"],
        ["git.git"] = ["git"],
        ["pocketbase"] = ["pocketbase"],
        ["sqlite"] = ["sqlite"],
        ["sqlite.sqlite"] = ["sqlite"],
        ["python"] = ["python"],
        ["python.python.3.13"] = ["python"],
        ["python.python.3.12"] = ["python"],
        ["dotnet"] = ["dotnet"],
        ["microsoft.dotnet.sdk.10"] = ["dotnet"],
        ["microsoft.dotnet.sdk.9"] = ["dotnet"],
        ["microsoft.dotnet.sdk.8"] = ["dotnet"],
        ["rust"] = ["rust"],
        ["rustlang.rustup"] = ["rust"],
        ["cargo"] = ["rust"],
        ["gcc"] = ["gcc", "mingw-w64"],
        ["mingw"] = ["mingw-w64", "gcc"],
        ["mingw-w64"] = ["mingw-w64", "gcc"],
        ["cmake"] = ["cmake"],
        ["kitware.cmake"] = ["cmake"],
        ["7zip"] = ["7zip"],
        ["7zip.7zip"] = ["7zip"],
        ["webview2"] = ["microsoft-edge"],
        ["vsbuildtools"] = ["visual-studio"],
        ["wails"] = ["wails"],
        ["wails2"] = ["wails"],
        ["wails3"] = ["wails"],
        ["tauri"] = ["tauri"],
        ["scoop"] = ["scoop"],
        ["choco"] = ["chocolatey"],
        ["chocolatey"] = ["chocolatey"],
        ["npm"] = ["npm"],
        ["pnpm"] = ["pnpm"],
        ["bun"] = ["bun"],
        ["oven-sh.bun"] = ["bun"],
        ["uv"] = ["uv"],
        ["astral-sh.uv"] = ["uv"],
        ["pip"] = ["pypi", "python"],
        ["pypi"] = ["pypi"],
        ["psgallery"] = ["powershell"],
        ["microsoft.powershell"] = ["powershell"],
        ["mozilla.firefox"] = ["firefox"],
        ["mozilla firefox"] = ["firefox"],
        ["firefox"] = ["firefox"],
        ["firefoxesr"] = ["firefox"],
        ["google.chrome"] = ["google-chrome", "chrome"],
        ["google chrome"] = ["google-chrome", "chrome"],
        ["chrome"] = ["google-chrome", "chrome"],
        ["brave.brave"] = ["brave"],
        ["brave browser"] = ["brave"],
        ["brave"] = ["brave"],
        ["microsoft.edge"] = ["microsoft-edge"],
        ["microsoft edge"] = ["microsoft-edge"],
        ["edge"] = ["microsoft-edge"],
        ["microsoft.visualstudiocode"] = ["visual-studio-code"],
        ["microsoft visual studio code"] = ["visual-studio-code"],
        ["visual studio code"] = ["visual-studio-code"],
        ["vscode"] = ["visual-studio-code"],
        ["zedindustries.zed"] = ["zed"],
        ["zed"] = ["zed"],
        ["google.antigravity"] = ["google-antigravity", "antigravity-google"],
        ["antigravity"] = ["google-antigravity", "antigravity-google"],
        ["notepad++.notepad++"] = ["notepadplusplus"],
        ["notepadplusplus"] = ["notepadplusplus"],
        ["notepad++"] = ["notepadplusplus"],
        ["discord.discord"] = ["discord"],
        ["discord"] = ["discord"],
        ["telegram.telegramdesktop"] = ["telegram"],
        ["telegram desktop"] = ["telegram"],
        ["telegram"] = ["telegram"],
        ["whatsapp.whatsapp"] = ["whatsapp"],
        ["whatsapp"] = ["whatsapp"],
        ["videolan.vlc"] = ["vlc-media-player"],
        ["vlc"] = ["vlc-media-player"],
        ["vlc media player"] = ["vlc-media-player"],
        ["spotify.spotify"] = ["spotify"],
        ["spotify"] = ["spotify"],
        ["obsidian.obsidian"] = ["obsidian"],
        ["obsidian"] = ["obsidian"],
        ["thedocumentfoundation.libreoffice"] = ["libreoffice"],
        ["libreoffice"] = ["libreoffice"],
        ["bitwarden.bitwarden"] = ["bitwarden"],
        ["bitwarden"] = ["bitwarden"],
        ["mozilla.thunderbird"] = ["thunderbird"],
        ["mozilla thunderbird"] = ["thunderbird"],
        ["mozillathunderbird"] = ["thunderbird"],
        ["mozillathunderbirdrelease"] = ["thunderbird"],
        ["thunderbird"] = ["thunderbird"],
        ["thunderbirdesr"] = ["thunderbird"],
        ["notion.notion"] = ["notion"],
        ["notion"] = ["notion"],
        ["zoom.zoom"] = ["zoom"],
        ["zoom"] = ["zoom"],
        ["slacktechnologies.slack"] = ["slack"],
        ["slack"] = ["slack"],
        ["google.googledrive"] = ["google-drive"],
        ["google drive"] = ["google-drive"],
        ["google-drive"] = ["google-drive"],
        ["qbittorrent.qbittorrent"] = ["qbittorrent"],
        ["qbittorrent"] = ["qbittorrent"],
        ["docker.dockerdesktop"] = ["docker"],
        ["docker"] = ["docker"],
        ["github.cli"] = ["github"],
        ["gh"] = ["github"],
        ["postman.postman"] = ["postman"],
        ["postman"] = ["postman"],
    };

    public static readonly TimeSpan IconDatabaseTtl = TimeSpan.FromHours(24);
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly object _syncLock = new();
    private Dictionary<string, IconMedia> _exact = new(StringComparer.Ordinal);
    private Dictionary<string, IconMedia> _lower = new(StringComparer.OrdinalIgnoreCase);
    private bool _loaded;
    private DateTime _lastAttemptUtc;

    public static IconDatabaseService Default { get; } = new();

    private static HttpClient CreateHttpClient() =>
        HttpClientFactory.Create(TimeSpan.FromSeconds(20), "UniDevUI/2.0 (Icon Database Sync)");

    public static string DefaultCachePath(string? appBaseDir = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(appBaseDir)
            ? AppContext.BaseDirectory
            : appBaseDir;
        var cleanBase = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.Combine(cleanBase, "data", "icon_database_v2.json");
    }

    public int EntryCount
    {
        get
        {
            lock (_syncLock)
            {
                return _lower.Count;
            }
        }
    }

    public void LoadFromFile(string cachePath)
    {
        var bytes = File.ReadAllBytes(cachePath);
        LoadFromBytes(bytes);
    }

    public void LoadFromBytes(ReadOnlySpan<byte> data)
    {
        using var doc = JsonDocument.Parse(data.ToArray());
        if (!doc.RootElement.TryGetProperty("icons_and_screenshots", out var root) ||
            root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Missing icons_and_screenshots in icon database JSON.");
        }

        var exact = new Dictionary<string, IconMedia>(StringComparer.Ordinal);
        var lower = new Dictionary<string, IconMedia>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in root.EnumerateObject())
        {
            var key = prop.Name.Trim();
            if (string.IsNullOrEmpty(key) || prop.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var icon = prop.Value.TryGetProperty("icon", out var iconProp)
                ? SanitizeHttpUrl(iconProp.GetString())
                : string.Empty;

            var shots = new List<string>();
            if (prop.Value.TryGetProperty("images", out var imgsProp) && imgsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var img in imgsProp.EnumerateArray())
                {
                    var clean = SanitizeHttpUrl(img.GetString());
                    if (!string.IsNullOrEmpty(clean))
                    {
                        shots.Add(clean);
                    }
                }
            }

            if (string.IsNullOrEmpty(icon) && shots.Count == 0)
            {
                continue;
            }

            var entry = new IconMedia(icon, shots);
            exact[key] = entry;
            if (!lower.TryGetValue(key, out var prev) || (string.IsNullOrEmpty(prev.Icon) && !string.IsNullOrEmpty(entry.Icon)))
            {
                lower[key] = entry;
            }
        }

        lock (_syncLock)
        {
            _exact = exact;
            _lower = lower;
            _loaded = true;
        }
    }

    public async Task<bool> EnsureSyncedAsync(
        string cachePath,
        string? endpointUrl = null,
        TimeSpan? ttl = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cachePath))
        {
            throw new ArgumentException("Empty icon cache path.", nameof(cachePath));
        }

        var targetUrl = string.IsNullOrWhiteSpace(endpointUrl) ? IconDatabaseUrl : endpointUrl.Trim();
        var effectiveTtl = ttl is { TotalSeconds: > 0 } ? ttl.Value : IconDatabaseTtl;

        try
        {
            var info = new FileInfo(cachePath);
            if (info.Exists && info.Length > 1024)
            {
                if (EntryCount == 0)
                {
                    try { LoadFromFile(cachePath); } catch { }
                }
                if (DateTime.UtcNow - info.LastWriteTimeUtc < effectiveTtl && EntryCount > 0)
                {
                    return false;
                }
            }
        }
        catch
        {
            // Ignore cache stat errors.
        }

        lock (_syncLock)
        {
            if (_lastAttemptUtc != DateTime.MinValue && DateTime.UtcNow - _lastAttemptUtc < TimeSpan.FromMinutes(2))
            {
                return false;
            }
            _lastAttemptUtc = DateTime.UtcNow;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));

        using var resp = await Http.GetAsync(targetUrl, timeoutCts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} from {targetUrl}");
        }

        var body = await resp.Content.ReadAsByteArrayAsync(timeoutCts.Token).ConfigureAwait(false);
        if (body.Length > 16 * 1024 * 1024)
        {
            throw new InvalidOperationException("Icon database exceeds 16 MB limit.");
        }

        LoadFromBytes(body);

        string? tmp = null;
        try
        {
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
            tmp = $"{cachePath}.tmp.{Guid.NewGuid():N}";
            await File.WriteAllBytesAsync(tmp, body, ct).ConfigureAwait(false);
            File.Move(tmp, cachePath, overwrite: true);
        }
        catch
        {
            // Bersihkan file sementara jika Move gagal agar tidak menumpuk di folder data/.
            if (!string.IsNullOrEmpty(tmp))
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        return true;
    }

    public IconMedia Lookup(string? manager, string? id, string? name)
    {
        Dictionary<string, IconMedia> exact;
        Dictionary<string, IconMedia> lower;
        bool loaded;

        lock (_syncLock)
        {
            loaded = _loaded;
            exact = _exact;
            lower = _lower;
        }

        if (!loaded || lower.Count == 0)
        {
            return new IconMedia(string.Empty, []);
        }

        foreach (var key in GenerateIconLookupKeys(manager, id, name))
        {
            if (exact.TryGetValue(key, out var m))
            {
                return new IconMedia(m.Icon, [.. m.Screenshots]);
            }
            if (lower.TryGetValue(key, out var ml))
            {
                return new IconMedia(ml.Icon, [.. ml.Screenshots]);
            }
        }

        return new IconMedia(string.Empty, []);
    }

    public static List<string> GenerateIconLookupKeys(string? manager, string? id, string? name)
    {
        var rawId = (id ?? string.Empty).Trim();
        var rawName = (name ?? string.Empty).Trim();
        var mgrNorm = PackageManagerHubService.NormalizeManager(manager);

        var mgrTitle = mgrNorm switch
        {
            PackageManagerHubService.ManagerScoop => "Scoop",
            PackageManagerHubService.ManagerChoco => "Chocolatey",
            PackageManagerHubService.ManagerNpm => "Npm",
            PackageManagerHubService.ManagerPnpm => "Pnpm",
            PackageManagerHubService.ManagerBun => "Bun",
            PackageManagerHubService.ManagerUv or PackageManagerHubService.ManagerPip => "Pip",
            PackageManagerHubService.ManagerCargo => "Cargo",
            PackageManagerHubService.ManagerDotnet => ".NET Tool",
            PackageManagerHubService.ManagerPSGallery => "PowerShell7",
            _ => "Winget",
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new List<string>();
        void Add(string? k)
        {
            var trimmed = (k ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
            {
                keys.Add(trimmed);
            }
        }

        if (!string.IsNullOrEmpty(rawId))
        {
            Add($"{mgrTitle}.{rawId}");
            Add(rawId);
        }

        switch (mgrNorm)
        {
            case PackageManagerHubService.ManagerWinget:
                if (rawId.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) ||
                    rawId.StartsWith(@"LOCAL\", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = rawId.Split('\\');
                    Add(parts[^1]);
                }
                else if (rawId.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase))
                {
                    var after = rawId[5..];
                    var idx = after.IndexOf('_');
                    if (idx > 0)
                    {
                        var pkgPart = after[..idx];
                        Add(pkgPart);
                        var dot = pkgPart.IndexOf('.');
                        if (dot >= 0 && dot + 1 < pkgPart.Length)
                        {
                            Add(pkgPart[(dot + 1)..]);
                        }
                    }
                }
                else
                {
                    var dot = rawId.IndexOf('.');
                    if (dot >= 0 && dot + 1 < rawId.Length)
                    {
                        var noPub = rawId[(dot + 1)..];
                        Add(noPub);
                        Add(SlugifyIconCandidate(noPub));
                        var dot2 = noPub.IndexOf('.');
                        if (dot2 > 0)
                        {
                            Add(noPub[..dot2]);
                        }
                    }
                }
                break;

            case PackageManagerHubService.ManagerScoop:
                var slash = rawId.LastIndexOf('/');
                var scoopBase = slash >= 0 && slash + 1 < rawId.Length ? rawId[(slash + 1)..] : rawId;
                Add(TrimSuffixFold(scoopBase, ".app"));
                break;

            case PackageManagerHubService.ManagerChoco:
                var chocoBase = TrimSuffixFold(rawId, ".install");
                chocoBase = TrimSuffixFold(chocoBase, ".portable");
                chocoBase = TrimSuffixFold(chocoBase, ".commandline");
                Add(chocoBase);
                break;
        }

        if (!string.IsNullOrEmpty(rawId))
        {
            Add(SlugifyIconCandidate(rawId));
        }

        if (!string.IsNullOrEmpty(rawName))
        {
            Add(rawName);
            Add(SlugifyIconCandidate(rawName));
            var paren = rawName.IndexOf('(');
            if (paren > 1)
            {
                var cleanName = rawName[..paren].Trim();
                Add(cleanName);
                Add(SlugifyIconCandidate(cleanName));
            }
        }

        return keys;
    }

    internal static string SlugifyIconCandidate(string raw)
    {
        var cleaned = raw.Trim();
        cleaned = TrimSuffixFold(cleaned, ".install");
        cleaned = TrimSuffixFold(cleaned, ".portable");
        cleaned = cleaned.ToLowerInvariant();

        var sb = new StringBuilder(cleaned.Length);
        var prevDash = false;
        foreach (var ch in cleaned)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if (sb.Length > 0 && !prevDash)
            {
                sb.Append('-');
                prevDash = true;
            }
        }
        return sb.ToString().Trim('-');
    }

    internal static string TrimSuffixFold(string s, string suffix) =>
        s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? s[..^suffix.Length] : s;

    public static List<string> ResolveTheSvgSlugCandidates(string? manager, string? id, string? name)
    {
        var rawId = (id ?? string.Empty).Trim();
        var rawName = (name ?? string.Empty).Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var slugs = new List<string>();

        void AddSlug(string? candidate)
        {
            var s = (candidate ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s))
            {
                return;
            }
            if (s.EndsWith("-browser", StringComparison.OrdinalIgnoreCase))
            {
                s = s[..^"-browser".Length].Trim('-');
            }
            if (string.IsNullOrEmpty(s) || s.Contains("-browser", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (seen.Add(s))
            {
                slugs.Add(s);
            }
        }

        void AddMappedOrSlug(string? input)
        {
            var t = (input ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(t))
            {
                return;
            }
            if (TheSvgKnownMappings.TryGetValue(t, out var mapped))
            {
                foreach (var m in mapped)
                {
                    AddSlug(m);
                }
            }
            AddSlug(SlugifyIconCandidate(t));
        }

        AddMappedOrSlug(rawId);

        if (!string.IsNullOrEmpty(rawId))
        {
            var dot = rawId.IndexOf('.');
            if (dot > 0 && dot + 1 < rawId.Length)
            {
                var tail = rawId[(dot + 1)..];
                AddMappedOrSlug(tail);
            }
            var slash = rawId.LastIndexOf('/');
            if (slash > 0 && slash + 1 < rawId.Length)
            {
                var tail = rawId[(slash + 1)..];
                AddMappedOrSlug(tail);
            }
        }

        if (!string.IsNullOrEmpty(rawName))
        {
            var plusNormalized = rawName.Replace("++", "plusplus", StringComparison.Ordinal);
            AddMappedOrSlug(plusNormalized);

            var paren = plusNormalized.IndexOf('(');
            if (paren > 1)
            {
                AddMappedOrSlug(plusNormalized[..paren].Trim());
            }

            if (rawName.EndsWith(" Browser", StringComparison.OrdinalIgnoreCase))
            {
                AddMappedOrSlug(rawName[..^" Browser".Length].Trim());
            }
        }

        if (slugs.Count == 0 && !string.IsNullOrWhiteSpace(manager))
        {
            AddMappedOrSlug(manager);
        }

        return slugs;
    }

    public static string FindTheSvgIconPath(string? iconsRootDir, string? manager, string? id, string? name)
    {
        if (string.IsNullOrWhiteSpace(iconsRootDir) || !Directory.Exists(iconsRootDir))
        {
            return string.Empty;
        }

        foreach (var slug in ResolveTheSvgSlugCandidates(manager, id, name))
        {
            if (slug.Contains("-browser", StringComparison.OrdinalIgnoreCase) ||
                slug.IndexOfAny(['\\', '/', ':']) >= 0)
            {
                continue;
            }

            var folder = Path.Combine(iconsRootDir, slug);
            if (!Directory.Exists(folder))
            {
                continue;
            }

            var darkSvg = Path.Combine(folder, "dark.svg");
            if (File.Exists(darkSvg))
            {
                return darkSvg;
            }

            var defaultSvg = Path.Combine(folder, "default.svg");
            if (File.Exists(defaultSvg))
            {
                return defaultSvg;
            }
        }

        return string.Empty;
    }

    public static string DefaultPortableSvgDir(string? appBaseDir = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(appBaseDir)
            ? AppContext.BaseDirectory
            : appBaseDir;
        var cleanBase = baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.Combine(cleanBase, "data", "icons");
    }

    public static string SanitizeIconCacheSlug(string? rawSlug)
    {
        var trimmed = (rawSlug ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(trimmed.Length);
        var prevDash = false;
        foreach (var ch in trimmed)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if ((ch is '-' or '_' or ' ' or '\t') && sb.Length > 0 && !prevDash)
            {
                sb.Append('-');
                prevDash = true;
            }
        }
        return sb.ToString().Trim('-');
    }

    public static string BuildIconifySearchUrl(string host, string query, int limit = 32, string? category = null)
    {
        var cleanHost = (host ?? string.Empty).Trim().TrimEnd('/');
        var cleanQuery = (query ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleanHost) || string.IsNullOrEmpty(cleanQuery))
        {
            return string.Empty;
        }
        var url = $"{cleanHost}/search?query={Uri.EscapeDataString(cleanQuery)}&limit={Math.Clamp(limit, 1, 64)}";
        var cleanCategory = (category ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(cleanCategory))
        {
            url += $"&category={Uri.EscapeDataString(cleanCategory)}";
        }
        return url;
    }

    public static string BuildIconifyBatchJsonUrl(string host, string prefix, IReadOnlyList<string> iconNames)
    {
        var cleanHost = (host ?? string.Empty).Trim().TrimEnd('/');
        var cleanPrefix = SanitizeIconCacheSlug(prefix);
        if (string.IsNullOrEmpty(cleanHost) || string.IsNullOrEmpty(cleanPrefix) || iconNames.Count == 0)
        {
            return string.Empty;
        }

        var sanitized = new List<string>(iconNames.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in iconNames)
        {
            var cleanName = SanitizeIconCacheSlug(name);
            if (!string.IsNullOrEmpty(cleanName) && seen.Add(cleanName))
            {
                sanitized.Add(cleanName);
            }
        }
        if (sanitized.Count == 0)
        {
            return string.Empty;
        }

        return $"{cleanHost}/{cleanPrefix}.json?icons={Uri.EscapeDataString(string.Join(',', sanitized))}";
    }

    public static List<string> BuildIconifyDirectLookupNames(IReadOnlyList<string> querySlugs, int maxNames = 14)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>(Math.Min(maxNames, 16));

        void Add(string? raw)
        {
            if (names.Count >= maxNames) return;
            var s = SanitizeIconCacheSlug(raw);
            if (!string.IsNullOrEmpty(s) && seen.Add(s))
            {
                names.Add(s);
            }
        }

        // Exact candidates first so exact slug matches take precedence over suffix variants.
        var baseLimit = Math.Min(querySlugs.Count, 5);
        for (var i = 0; i < baseLimit; i++)
        {
            Add(querySlugs[i]);
        }

        string[] suffixes = ["-color", "-icon", "-original", "-plain", "-ai"];
        var variantBaseLimit = Math.Min(querySlugs.Count, 2);
        for (var i = 0; i < variantBaseLimit; i++)
        {
            var baseSlug = SanitizeIconCacheSlug(querySlugs[i]);
            if (string.IsNullOrEmpty(baseSlug)) continue;
            foreach (var sfx in suffixes)
            {
                Add(baseSlug + sfx);
            }
        }

        return names;
    }

    public static string? TrySelectMatchFromBatchJson(string? batchJson, IReadOnlyList<string> orderedNames)
    {
        if (string.IsNullOrWhiteSpace(batchJson) || orderedNames.Count == 0)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(batchJson);
            var root = doc.RootElement;
            var hasIcons = root.TryGetProperty("icons", out var iconsProp) && iconsProp.ValueKind == JsonValueKind.Object;
            var hasAliases = root.TryGetProperty("aliases", out var aliasesProp) && aliasesProp.ValueKind == JsonValueKind.Object;
            if (!hasIcons && !hasAliases)
            {
                return null;
            }

            foreach (var candidate in orderedNames)
            {
                var clean = SanitizeIconCacheSlug(candidate);
                if (string.IsNullOrEmpty(clean)) continue;

                if (hasIcons && iconsProp.TryGetProperty(clean, out _))
                {
                    return clean;
                }
                if (hasAliases && aliasesProp.TryGetProperty(clean, out _))
                {
                    return clean;
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static readonly string[] FaviconBlockedDomains =
    [
        "github.com",
        "githubusercontent.com",
        "gitlab.com",
        "bitbucket.org",
        "codeberg.org",
        "sourceforge.net",
        "npmjs.com",
        "npmjs.org",
        "pypi.org",
        "crates.io",
        "docs.rs",
        "nuget.org",
        "powershellgallery.com",
        "chocolatey.org",
        "scoop.sh",
        "winget.run",
        "winstall.app",
    ];

    public static string BuildGoogleFaviconUrl(string? homepageUrl, int size = 64)
    {
        var cleanUrl = SanitizeHttpUrl(homepageUrl);
        if (string.IsNullOrEmpty(cleanUrl))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(cleanUrl, UriKind.Absolute, out var uri) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return string.Empty;
        }

        var host = uri.Host.Trim().TrimEnd('.').ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        if (string.IsNullOrEmpty(host) ||
            !host.Contains('.') ||
            host.Equals("localhost", StringComparison.Ordinal) ||
            System.Net.IPAddress.TryParse(host, out _))
        {
            return string.Empty;
        }

        foreach (var blocked in FaviconBlockedDomains)
        {
            if (host.Equals(blocked, StringComparison.Ordinal) ||
                host.EndsWith("." + blocked, StringComparison.Ordinal))
            {
                return string.Empty;
            }
        }

        var clampedSize = Math.Clamp(size, 32, 128);
        return $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(host)}&sz={clampedSize}";
    }

    public static string BuildIconifySvgUrl(string host, string prefix, string iconName)
    {
        var cleanHost = (host ?? string.Empty).Trim().TrimEnd('/');
        var cleanPrefix = SanitizeIconCacheSlug(prefix);
        var cleanName = SanitizeIconCacheSlug(iconName);
        if (string.IsNullOrEmpty(cleanHost) || string.IsNullOrEmpty(cleanPrefix) || string.IsNullOrEmpty(cleanName))
        {
            return string.Empty;
        }
        return $"{cleanHost}/{cleanPrefix}/{cleanName}.svg";
    }

    /// <summary>
    /// Builds an ordered list of concise search/matching slugs for Iconify API lookup,
    /// prioritizing publisher-free product names and stripped display names before full package IDs.
    /// </summary>
    public static List<string> ResolveIconifyQueryCandidates(string? manager, string? id, string? name)
    {
        var rawId = (id ?? string.Empty).Trim();
        var rawName = (name ?? string.Empty).Trim();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();

        void AddCandidate(string? raw)
        {
            var s = SanitizeIconCacheSlug(raw);
            if (string.IsNullOrEmpty(s) || s.Length < 2)
            {
                return;
            }
            if (s.EndsWith("-browser", StringComparison.OrdinalIgnoreCase))
            {
                s = s[..^"-browser".Length].Trim('-');
            }
            if (string.IsNullOrEmpty(s) || s.Length < 2 || s.Contains("-browser", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (IsVersionOrNumericOnly(s) || GenericIconTokens.Contains(s))
            {
                return;
            }
            if (seen.Add(s))
            {
                candidates.Add(s);
            }
        }

        void AddKnownMapping(string? key)
        {
            var t = (key ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(t) && TheSvgKnownMappings.TryGetValue(t, out var mapped))
            {
                foreach (var m in mapped)
                {
                    AddCandidate(m);
                }
            }
        }

        // 1. Explicit curated mappings first
        AddKnownMapping(rawId);
        AddKnownMapping(rawName);

        // Normalize ARP\, MSIX\, LOCAL\ and skip opaque MS Store IDs (e.g. 9NZVDKPMR9RD) or GUIDs
        var effectiveId = NormalizePackageIdForIconLookup(rawId);

        // 2. Publisher-free product name from normalized package ID (e.g. "DenoLand.Deno" -> "deno", "@opencode/cli" -> "opencode")
        if (!string.IsNullOrEmpty(effectiveId))
        {
            AddKnownMapping(effectiveId);

            if (effectiveId.StartsWith('@') && effectiveId.Contains('/'))
            {
                var slash = effectiveId.IndexOf('/');
                var scope = effectiveId[1..slash].Trim();
                var pkg = effectiveId[(slash + 1)..].Trim();
                AddKnownMapping(pkg);
                AddKnownMapping(scope);
                AddCandidate(pkg);
                AddCandidate(scope);
                AddCandidate($"{scope}-{pkg}");
            }
            else if (effectiveId.Contains('/'))
            {
                var slash = effectiveId.LastIndexOf('/');
                var tail = effectiveId[(slash + 1)..].Trim();
                AddKnownMapping(tail);
                AddCandidate(StripTrailingVersionTokens(tail));
            }
            else if (effectiveId.Contains('.'))
            {
                var parts = effectiveId.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length >= 2)
                {
                    // Drop publisher prefix (parts[0]) and trailing numeric version / locale segments (e.g. ".4", ".3.13", ".en-US")
                    var nonVerTail = parts.Skip(1)
                        .Where(p => !IsVersionOrNumericOnly(p) && !IsLocaleSegment(p))
                        .ToArray();
                    if (nonVerTail.Length > 0)
                    {
                        var joinedTail = string.Join('-', nonVerTail);
                        AddKnownMapping(joinedTail);
                        var camelSplitTail = SplitCamelCase(joinedTail);
                        AddKnownMapping(camelSplitTail);
                        AddCandidate(camelSplitTail);
                        AddCandidate(joinedTail);

                        // Also try stripping trailing generic channel words from MSIX/Winget names (e.g. MozillaThunderbirdRelease -> thunderbird)
                        var strippedTail = StripTrailingGenericChannelSuffix(joinedTail);
                        if (!string.Equals(strippedTail, joinedTail, StringComparison.OrdinalIgnoreCase))
                        {
                            AddKnownMapping(strippedTail);
                            AddCandidate(SplitCamelCase(strippedTail));
                            AddCandidate(strippedTail);
                        }

                        if (nonVerTail.Length > 1)
                        {
                            AddKnownMapping(nonVerTail[0]);
                            AddCandidate(SplitCamelCase(nonVerTail[0]));
                            AddCandidate(nonVerTail[0]);
                            AddKnownMapping(nonVerTail[^1]);
                            AddCandidate(SplitCamelCase(nonVerTail[^1]));
                            AddCandidate(nonVerTail[^1]);
                        }
                    }
                }
            }
            else
            {
                var cleanId = StripTrailingVersionTokens(effectiveId);
                AddKnownMapping(cleanId);
                AddCandidate(cleanId);
                AddCandidate(SplitCamelCase(cleanId));
            }
        }

        // 3. Clean display name without parentheticals or version numbers (e.g. "Mozilla Firefox (x64 en-US)" -> "firefox", "Laragon 6.0.0" -> "laragon")
        if (!string.IsNullOrEmpty(rawName))
        {
            var cleaned = rawName.Replace("++", "plusplus", StringComparison.Ordinal);
            var paren = cleaned.IndexOf('(');
            if (paren > 1)
            {
                cleaned = cleaned[..paren].Trim();
            }
            if (cleaned.EndsWith(" Browser", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[..^" Browser".Length].Trim();
            }

            var withoutVer = StripTrailingVersionTokens(cleaned);
            AddKnownMapping(withoutVer);
            AddCandidate(withoutVer);

            // Extract significant individual tokens for multi-word names, skipping publisher prefixes
            // so "Mozilla Firefox" yields "firefox" (not "mozilla") and "Mozilla Thunderbird ESR" yields "thunderbird".
            var tokens = withoutVer.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tokens.Length >= 2)
            {
                var publisherNorm = effectiveId.Contains('.')
                    ? SanitizeIconCacheSlug(effectiveId[..effectiveId.IndexOf('.')])
                    : string.Empty;

                var productTokens = tokens
                    .Select(SanitizeIconCacheSlug)
                    .Where(t => t.Length >= 3 &&
                                !IsVersionOrNumericOnly(t) &&
                                !GenericIconTokens.Contains(t) &&
                                !KnownPublisherTokens.Contains(t) &&
                                !string.Equals(t, publisherNorm, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (productTokens.Count >= 2)
                {
                    var joinedProduct = string.Join('-', productTokens);
                    AddKnownMapping(joinedProduct);
                    AddCandidate(joinedProduct);
                }
                foreach (var token in productTokens)
                {
                    AddKnownMapping(token);
                    AddCandidate(token);
                }
            }
        }

        // 4. Append remaining standard thesvg slugs as final fallback (skipping raw ARP/MSIX/GUID/Store IDs)
        foreach (var s in ResolveTheSvgSlugCandidates(manager, effectiveId, rawName))
        {
            if (!KnownPublisherTokens.Contains(s))
            {
                AddCandidate(s);
            }
        }

        return candidates;
    }

    internal static string NormalizePackageIdForIconLookup(string? rawId)
    {
        var id = (rawId ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(id))
        {
            return string.Empty;
        }

        if (id.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith(@"LOCAL\", StringComparison.OrdinalIgnoreCase))
        {
            var lastSlash = id.LastIndexOf('\\');
            var tail = lastSlash >= 0 && lastSlash + 1 < id.Length ? id[(lastSlash + 1)..].Trim() : string.Empty;
            if (string.IsNullOrEmpty(tail) || LooksLikeGuidOrOpaqueId(tail))
            {
                return string.Empty;
            }
            return tail;
        }

        if (id.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase))
        {
            var rest = id[5..].Trim();
            var underscore = rest.IndexOf('_');
            if (underscore > 0)
            {
                rest = rest[..underscore].Trim();
            }
            return LooksLikeGuidOrOpaqueId(rest) ? string.Empty : rest;
        }

        if (LooksLikeGuidOrOpaqueId(id))
        {
            return string.Empty;
        }

        return id;
    }

    private static bool LooksLikeGuidOrOpaqueId(string value)
    {
        var v = value.Trim();
        if (string.IsNullOrEmpty(v)) return true;

        // Registry GUIDs such as {2BA535F4-FEF9-45E1-9FF6-66C4E0F629FF} or {98A4...}_is1 or 32-hex hashes
        if (v.StartsWith('{') || v.Contains("}_", StringComparison.Ordinal))
        {
            return true;
        }
        if (Guid.TryParse(v, out _))
        {
            return true;
        }

        // 32+ char hex hash (e.g. Chrome/Edge PWA ARP IDs)
        if (v.Length >= 24 && v.All(ch => (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F') || ch == '-'))
        {
            return true;
        }

        // Microsoft Store 12-char opaque product IDs (e.g. 9NZVDKPMR9RD, 9MX7TGVGQFCL, XP89DCGQ3K6VLD)
        if (v.Length is >= 10 and <= 16 &&
            !v.Contains('.') && !v.Contains('-') && !v.Contains(' ') &&
            (v.StartsWith('9') || v.StartsWith("XP", StringComparison.OrdinalIgnoreCase)) &&
            v.All(ch => (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) &&
            v.Any(char.IsDigit) && v.Any(char.IsLetter))
        {
            return true;
        }

        return false;
    }

    private static bool IsLocaleSegment(string part)
    {
        var p = part.Trim();
        if (p.Length == 2 && p.All(char.IsLetter)) return true;
        if (p.Length == 5 && p[2] == '-' && char.IsLetter(p[0]) && char.IsLetter(p[1]) && char.IsLetter(p[3]) && char.IsLetter(p[4])) return true;
        return false;
    }

    private static string StripTrailingGenericChannelSuffix(string value)
    {
        string[] suffixes = ["Release", "Beta", "Nightly", "ESR", "Desktop", "App", "Client"];
        var cur = value;
        foreach (var sfx in suffixes)
        {
            if (cur.Length > sfx.Length + 2 && cur.EndsWith(sfx, StringComparison.OrdinalIgnoreCase))
            {
                cur = cur[..^sfx.Length].TrimEnd('-', '_');
            }
        }
        return cur;
    }

    private static bool IsVersionOrNumericOnly(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return true;
        var hasDigit = false;
        foreach (var ch in s)
        {
            if (char.IsDigit(ch))
            {
                hasDigit = true;
            }
            else if (ch is not ('.' or '-' or 'v' or 'V' or '+'))
            {
                return false;
            }
        }
        return hasDigit;
    }

    private static string StripTrailingVersionTokens(string raw)
    {
        var tokens = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        while (tokens.Count > 1 && (IsVersionOrNumericOnly(tokens[^1]) || GenericIconTokens.Contains(tokens[^1])))
        {
            tokens.RemoveAt(tokens.Count - 1);
        }
        return string.Join(' ', tokens);
    }

    internal static string SplitCamelCase(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder(raw.Length + 4);
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (i > 0 && char.IsUpper(ch))
            {
                var prev = raw[i - 1];
                var nextIsLower = i + 1 < raw.Length && char.IsLower(raw[i + 1]);
                if (char.IsLower(prev) || char.IsDigit(prev) || (char.IsUpper(prev) && nextIsLower))
                {
                    sb.Append('-');
                }
            }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    public static (string Prefix, string Name)? TrySelectBestIconifyMatch(string? searchJson, IReadOnlyList<string> candidateSlugs)
    {
        if (string.IsNullOrWhiteSpace(searchJson) || candidateSlugs.Count == 0)
        {
            return null;
        }

        var slugSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in candidateSlugs)
        {
            var clean = SanitizeIconCacheSlug(s);
            if (!string.IsNullOrEmpty(clean))
            {
                slugSet.Add(clean);
            }
        }
        if (slugSet.Count == 0)
        {
            return null;
        }

        string[] rank1Suffixes = ["-icon", "-original", "-color", "-plain", "-logo", "-ai"];
        string[] rank2Suffixes = ["-dark", "-light", "-wordmark", "-app", "-desktop", "-symbol"];

        try
        {
            using var doc = JsonDocument.Parse(searchJson);
            if (!doc.RootElement.TryGetProperty("icons", out var iconsProp) ||
                iconsProp.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            (string Prefix, string Name)? best = null;
            var bestScore = int.MaxValue;

            foreach (var item in iconsProp.EnumerateArray())
            {
                var full = item.GetString();
                if (string.IsNullOrWhiteSpace(full)) continue;

                var colon = full.IndexOf(':');
                if (colon <= 0 || colon + 1 >= full.Length) continue;

                var prefix = full[..colon].Trim().ToLowerInvariant();
                var name = full[(colon + 1)..].Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(name) || name.Contains("-browser", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var prefixRank = Array.FindIndex(IconifyBrandPrefixes, p => string.Equals(p, prefix, StringComparison.OrdinalIgnoreCase));
                var isColorfulBrand = prefixRank >= 0 && prefixRank < ColorfulBrandPrefixCount;
                var effectivePrefixRank = prefixRank >= 0 ? prefixRank : 50;
                var palettePenalty = isColorfulBrand ? 0 : 120;

                int matchRank = -1;
                if (slugSet.Contains(name))
                {
                    matchRank = 0;
                }
                else
                {
                    foreach (var sfx in rank1Suffixes)
                    {
                        if (name.EndsWith(sfx, StringComparison.Ordinal) && slugSet.Contains(name[..^sfx.Length]))
                        {
                            matchRank = 1;
                            break;
                        }
                    }

                    if (matchRank < 0 && name.StartsWith("file-type-", StringComparison.Ordinal) && slugSet.Contains(name["file-type-".Length..]))
                    {
                        matchRank = 1;
                    }

                    if (matchRank < 0)
                    {
                        foreach (var sfx in rank2Suffixes)
                        {
                            if (name.EndsWith(sfx, StringComparison.Ordinal) && slugSet.Contains(name[..^sfx.Length]))
                            {
                                matchRank = 2;
                                break;
                            }
                        }
                    }
                }

                if (matchRank < 0)
                {
                    continue;
                }

                var score = palettePenalty + (matchRank * 50) + effectivePrefixRank;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = (prefix, name);
                }
            }

            return best;
        }
        catch
        {
            return null;
        }
    }

    public static string BuildMonogram(string? name, string? id)
    {
        var source = !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : (id ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(source))
        {
            return "?";
        }

        var parts = source.Split([' ', '-', '_', '.', '/', '\\', '@'], StringSplitOptions.RemoveEmptyEntries);
        var initials = new List<char>(2);
        foreach (var part in parts)
        {
            foreach (var ch in part)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    initials.Add(char.ToUpperInvariant(ch));
                    break;
                }
            }
            if (initials.Count >= 2)
            {
                return new string(initials.ToArray());
            }
        }

        var flat = new List<char>(2);
        foreach (var ch in source)
        {
            if (char.IsLetterOrDigit(ch))
            {
                flat.Add(char.ToUpperInvariant(ch));
                if (flat.Count >= 2)
                {
                    break;
                }
            }
        }

        return flat.Count > 0 ? new string(flat.ToArray()) : "?";
    }

    public static string ComputeCacheFileName(string? url)
    {
        var clean = SanitizeHttpUrl(url);
        if (string.IsNullOrEmpty(clean))
        {
            return string.Empty;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(clean));
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant() + ".img";
    }

    private static readonly Regex SvgPaintAttrRegex = new(
        @"\b(?<attr>fill|stroke)\s*=\s*(?<q>[""'])(?<val>[^""']+)(?:\k<q>)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SvgPaintStyleRegex = new(
        @"(?<prefix>\b(?:fill|stroke)\s*:\s*)(?<val>[^;""']+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SvgAlphaMaskBlockRegex = new(
        @"<mask\b[^>]*mask-type\s*[:=][^>]*alpha[^>]*>[\s\S]*?</mask>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SvgRootTagRegex = new(
        @"<svg\b[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SvgViewBoxRegex = new(
        @"\bviewBox\s*=\s*[""']\s*[-+]?\d*\.?\d+[\s,]+[-+]?\d*\.?\d+[\s,]+(?<w>\d*\.?\d+)[\s,]+(?<h>\d*\.?\d+)\s*[""']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SvgRelativeDimRegex = new(
        @"\b(?<attr>width|height)\s*=\s*(?<q>[""'])\s*[-+]?\d*\.?\d+\s*(?:em|rem|ex|%)\s*\k<q>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Replaces relative root SVG dimensions (such as Iconify's width="1em" height="1em")
    /// with explicit numeric viewBox dimensions so Svg.Skia renders the icon crisply without needing ?height= on the API URL.
    /// </summary>
    public static string NormalizeSvgDimensionsForSkia(string? svgXml)
    {
        if (string.IsNullOrWhiteSpace(svgXml))
        {
            return svgXml ?? string.Empty;
        }

        return SvgRootTagRegex.Replace(svgXml, rootMatch =>
        {
            var tag = rootMatch.Value;
            if (!SvgRelativeDimRegex.IsMatch(tag))
            {
                return tag;
            }

            var vb = SvgViewBoxRegex.Match(tag);
            var vbW = vb.Success ? vb.Groups["w"].Value : "24";
            var vbH = vb.Success ? vb.Groups["h"].Value : "24";

            return SvgRelativeDimRegex.Replace(tag, dimMatch =>
            {
                var attr = dimMatch.Groups["attr"].Value;
                var q = dimMatch.Groups["q"].Value;
                var replacement = attr.Equals("width", StringComparison.OrdinalIgnoreCase) ? vbW : vbH;
                return $"{attr}={q}{replacement}{q}";
            });
        }, 1);
    }

    /// <summary>
    /// Ensures monochrome black / dark-only / currentColor SVGs remain clearly legible on the Zed dark theme
    /// while leaving colorful multi-tone icons completely untouched, normalizes relative em dimensions,
    /// and normalizes Figma alpha masks for Skia.
    /// </summary>
    public static string NormalizeSvgForDarkTheme(string? svgXml)
    {
        if (string.IsNullOrWhiteSpace(svgXml))
        {
            return svgXml ?? string.Empty;
        }

        var updated = NormalizeSvgDimensionsForSkia(svgXml);
        updated = Regex.Replace(updated, "currentColor", "#E6EAF0", RegexOptions.IgnoreCase);

        var paintValues = new List<string>();
        foreach (Match m in SvgPaintAttrRegex.Matches(updated))
        {
            paintValues.Add(m.Groups["val"].Value.Trim());
        }
        foreach (Match m in SvgPaintStyleRegex.Matches(updated))
        {
            paintValues.Add(m.Groups["val"].Value.Trim());
        }

        var hasGradientOrUrlPaint = paintValues.Any(v => v.StartsWith("url(", StringComparison.OrdinalIgnoreCase));
        if (hasGradientOrUrlPaint)
        {
            return NormalizeAlphaMasksForSkia(updated);
        }

        var concrete = paintValues
            .Where(v => !string.IsNullOrEmpty(v) &&
                        !v.Equals("none", StringComparison.OrdinalIgnoreCase) &&
                        !v.Equals("transparent", StringComparison.OrdinalIgnoreCase) &&
                        !v.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (concrete.Count == 0)
        {
            // Implicit black SVG (no explicit fill declared) -> default fill on root <svg>
            updated = Regex.Replace(
                updated,
                @"<svg(?=\s|>)",
                "<svg fill=\"#E6EAF0\"",
                RegexOptions.IgnoreCase,
                TimeSpan.FromSeconds(1));
            return NormalizeAlphaMasksForSkia(updated);
        }

        var hasLightOrColorful = concrete.Any(v => !IsDarkOnlyPaint(v));
        if (hasLightOrColorful)
        {
            return NormalizeAlphaMasksForSkia(updated);
        }

        updated = SvgPaintAttrRegex.Replace(updated, m =>
        {
            var val = m.Groups["val"].Value.Trim();
            return IsDarkOnlyPaint(val)
                ? $"{m.Groups["attr"].Value}={m.Groups["q"].Value}#E6EAF0{m.Groups["q"].Value}"
                : m.Value;
        });

        updated = SvgPaintStyleRegex.Replace(updated, m =>
        {
            var val = m.Groups["val"].Value.Trim();
            return IsDarkOnlyPaint(val)
                ? $"{m.Groups["prefix"].Value}#E6EAF0"
                : m.Value;
        });

        return NormalizeAlphaMasksForSkia(updated);
    }

    // Svg.Skia evaluates <mask> using luminance rather than CSS mask-type:alpha,
    // so alpha masks exported from Figma with fill="black" become #FFFFFF to remain opaque.
    private static string NormalizeAlphaMasksForSkia(string svgXml) =>
        SvgAlphaMaskBlockRegex.Replace(svgXml, maskMatch =>
        {
            var block = SvgPaintAttrRegex.Replace(maskMatch.Value, attrMatch =>
            {
                if (!attrMatch.Groups["attr"].Value.Equals("fill", StringComparison.OrdinalIgnoreCase))
                {
                    return attrMatch.Value;
                }
                var val = attrMatch.Groups["val"].Value.Trim();
                if (string.IsNullOrEmpty(val) ||
                    val.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                    val.Equals("transparent", StringComparison.OrdinalIgnoreCase) ||
                    val.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
                {
                    return attrMatch.Value;
                }
                var q = attrMatch.Groups["q"].Value;
                return $"{attrMatch.Groups["attr"].Value}={q}#FFFFFF{q}";
            });

            return SvgPaintStyleRegex.Replace(block, styleMatch =>
            {
                if (!styleMatch.Groups["prefix"].Value.StartsWith("fill", StringComparison.OrdinalIgnoreCase))
                {
                    return styleMatch.Value;
                }
                var val = styleMatch.Groups["val"].Value.Trim();
                if (string.IsNullOrEmpty(val) ||
                    val.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                    val.Equals("transparent", StringComparison.OrdinalIgnoreCase) ||
                    val.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
                {
                    return styleMatch.Value;
                }
                return $"{styleMatch.Groups["prefix"].Value}#FFFFFF";
            });
        });

    private static bool IsDarkOnlyPaint(string paint)
    {
        var p = paint.Trim().ToLowerInvariant();
        if (p is "black" or "#000" or "#000000")
        {
            return true;
        }
        if (p.StartsWith('#') && p.Length == 4 &&
            int.TryParse($"{p[1]}{p[1]}", System.Globalization.NumberStyles.HexNumber, null, out var r3) &&
            int.TryParse($"{p[2]}{p[2]}", System.Globalization.NumberStyles.HexNumber, null, out var g3) &&
            int.TryParse($"{p[3]}{p[3]}", System.Globalization.NumberStyles.HexNumber, null, out var b3))
        {
            return ((0.2126 * r3) + (0.7152 * g3) + (0.0722 * b3)) / 255.0 < 0.22;
        }
        if (p.StartsWith('#') && (p.Length == 7 || p.Length == 9) &&
            int.TryParse(p.AsSpan(1, 2), System.Globalization.NumberStyles.HexNumber, null, out var r6) &&
            int.TryParse(p.AsSpan(3, 2), System.Globalization.NumberStyles.HexNumber, null, out var g6) &&
            int.TryParse(p.AsSpan(5, 2), System.Globalization.NumberStyles.HexNumber, null, out var b6))
        {
            return ((0.2126 * r6) + (0.7152 * g6) + (0.0722 * b6)) / 255.0 < 0.22;
        }
        return false;
    }

    internal static string SanitizeHttpUrl(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            trimmed = "https:" + trimmed;
        }
        return trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : string.Empty;
    }
}
