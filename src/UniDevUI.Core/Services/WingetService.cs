using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static class WingetService
{
    private const string WingetMsixBundleUrl =
        "https://github.com/microsoft/winget-cli/releases/latest/download/Microsoft.DesktopAppInstaller_8wekyb3d8bbwe.msixbundle";

    private sealed record AliasRule(string[] Prefixes, string Publisher = "");

    private static readonly Dictionary<string, AliasRule> AliasRulesByKey = new(StringComparer.OrdinalIgnoreCase)
    {
        ["firefox"] = new(["mozilla firefox"], "mozilla"),
        ["mozilla.firefox"] = new(["mozilla firefox"], "mozilla"),
        ["chrome"] = new(["google chrome"], "google"),
        ["google.chrome"] = new(["google chrome"], "google"),
        ["brave"] = new(["brave"], "brave"),
        ["brave.brave"] = new(["brave"], "brave"),
        ["nanazip"] = new(["nanazip"]),
        ["m2team.nanazip"] = new(["nanazip"]),
        ["winrar"] = new(["winrar"]),
        ["rarlab.winrar"] = new(["winrar"]),
        ["revo"] = new(["revo uninstaller"], "revo"),
        ["revouninstaller.revouninstaller"] = new(["revo uninstaller"], "revo"),
        ["lightshot"] = new(["lightshot"], "skillbrains"),
        ["skillbrains.lightshot"] = new(["lightshot"], "skillbrains"),
        ["stirlingpdf"] = new(["stirling-pdf", "stirling pdf"]),
        ["stirlingtools.stirlingpdf"] = new(["stirling-pdf", "stirling pdf"]),
        ["powershell7"] = new(["powershell 7", "powershell-7"], "microsoft"),
        ["microsoft.powershell"] = new(["powershell 7", "powershell-7"], "microsoft"),
        ["windowsterminal"] = new(["windows terminal"]),
        ["microsoft.windowsterminal"] = new(["windows terminal"]),
        ["notepadpp"] = new(["notepad++"], "notepad++"),
        ["notepad++.notepad++"] = new(["notepad++"], "notepad++"),
        ["emeditor"] = new(["emeditor"], "emurasoft"),
        ["emurasoft.emeditor"] = new(["emeditor"], "emurasoft"),
        ["sublimetext"] = new(["sublime text"], "sublime"),
        ["sublimehq.sublimetext.4"] = new(["sublime text"], "sublime"),
        ["vscode"] = new(["microsoft visual studio code"], "microsoft"),
        ["microsoft.visualstudiocode"] = new(["microsoft visual studio code"], "microsoft"),
        ["antigravity"] = new(["antigravity"], "google"),
        ["google.antigravity"] = new(["antigravity"], "google"),
        ["laragon"] = new(["laragon"]),
        ["lengockhoa.laragon"] = new(["laragon"]),
        ["vlc"] = new(["vlc media player"], "videolan"),
        ["videolan.vlc"] = new(["vlc media player"], "videolan"),
        ["vcredist"] = new(["microsoft visual c++ 2015", "microsoft visual c++ v14 redistributable (x64)"], "microsoft"),
        ["microsoft.vcredist.2015+.x64"] = new(["microsoft visual c++ 2015", "microsoft visual c++ v14 redistributable (x64)"], "microsoft"),
        ["libreoffice"] = new(["libreoffice"], "document foundation"),
        ["thedocumentfoundation.libreoffice"] = new(["libreoffice"], "document foundation"),
        ["whatsapp"] = new(["whatsapp"]),
        ["9nksqgp7f2nh"] = new(["whatsapp"]),
        ["telegram"] = new(["telegram desktop"], "telegram"),
        ["telegram.telegramdesktop"] = new(["telegram desktop"], "telegram"),
        ["discord"] = new(["discord"], "discord"),
        ["discord.discord"] = new(["discord"], "discord"),
        ["thunderbird"] = new(["mozilla thunderbird"], "mozilla"),
        ["mozilla.thunderbird"] = new(["mozilla thunderbird"], "mozilla"),
        ["googledrive"] = new(["google drive"], "google"),
        ["google.googledrive"] = new(["google drive"], "google"),
        ["idm"] = new(["internet download manager"], "tonec"),
        ["tonec.internetdownloadmanager"] = new(["internet download manager"], "tonec"),
        ["xdm"] = new(["xtreme download manager"]),
        ["subhra74.xtremedownloadmanager"] = new(["xtreme download manager"]),
        ["fdm"] = new(["free download manager"], "softdeluxe"),
        ["softdeluxe.freedownloadmanager"] = new(["free download manager"], "softdeluxe"),
    };

    private static readonly string[] ChannelMarkers =
    [
        "beta",
        "canary",
        "nightly",
        "insiders",
        "esr",
        "developer edition",
        "maintenance service",
        "helper",
        "updater",
    ];

    private static readonly string[] UserMicrosoftIdPrefixes =
    [
        "microsoft.visualstudiocode",
        "microsoft.visualstudio",
        "microsoft.powershell",
        "microsoft.dotnet",
        "microsoft.powertoys",
        "microsoft.office",
        "microsoft.sqlserver",
        "microsoft.azure",
        "microsoft.openjdk",
        "microsoft.sysinternals",
        "microsoft.git",
        "microsoft.vcredist",
        "microsoft.windowssdk",
        "microsoft.windows.sdk",
        "microsoft.teams",
        "microsoft.bingwallpaper",
        "microsoft.devhome",
        "microsoft.edit",
        "microsoft.wingetcreate",
        "microsoft.msixpackagingtool",
    ];

    private static readonly string[] WindowsBuiltInIdPrefixes =
    [
        "microsoft.appinstaller",
        "microsoft.desktopappinstaller",
        "microsoft.edge",
        "microsoft.windowsterminal",
        "microsoft.windowsappruntime",
        "microsoft.winappruntime",
        "microsoft.ui.xaml",
        "microsoft.vclibs",
        "microsoft.net.native",
        "microsoft.services.store",
        "microsoft.winget.",
        "microsoft.sechealthui",
        "microsoft.windowscalculator",
        "microsoft.windowsnotepad",
        "microsoft.windows.photos",
        "microsoft.paint",
        "microsoft.screensketch",
        "microsoft.windowsalarms",
        "microsoft.windowscamera",
        "microsoft.windowssoundrecorder",
        "microsoft.windowsstore",
        "microsoft.windowsfeedbackhub",
        "microsoft.gethelp",
        "microsoft.getstarted",
        "microsoft.people",
        "microsoft.yourphone",
        "microsoft.zunemusic",
        "microsoft.zunevideo",
        "microsoft.gamingapp",
        "microsoft.gamingservices",
        "microsoft.xbox",
        "microsoft.bing",
        "microsoft.todos",
        "microsoft.stickynotes",
        "microsoft.powerautomatedesktop",
        "microsoft.quickassist",
        "microsoft.copilot",
        "microsoft.startexperiencesapp",
        "microsoft.storepurchaseapp",
        "microsoft.onedrive",
        "microsoft.outlookforwindows",
        "microsoft.av1videoextension",
        "microsoft.avcencodervideoextension",
        "microsoft.heifimageextension",
        "microsoft.hevcvideoextension",
        "microsoft.mpeg2videoextension",
        "microsoft.rawimageextension",
        "microsoft.vp9videoextensions",
        "microsoft.webmediaextensions",
        "microsoft.webpimageextension",
        "microsoft.applicationcompatibilityenhancements",
        "microsoft.languageexperiencepack",
        "microsoft.storeengagement",
        "microsoft.mspaint",
        "microsoft.windowsmaps",
        "microsoft.windowscommunicationsapps",
        "microsoft.wallet",
        "microsoft.mixedreality",
        "microsoft.3dbuilder",
        "microsoft.549981c3f5f10",
        "microsoftcorporationii.",
        "microsoftwindows.",
        "clipchamp.clipchamp",
    ];

    private static readonly string[] WindowsBuiltInNamePrefixes =
    [
        "windows calculator",
        "windows notepad",
        "windows media player",
        "windows photo viewer",
        "windows photos",
        "windows security",
        "windows terminal",
        "windows clock",
        "windows camera",
        "windows sound recorder",
        "windows voice recorder",
        "windows maps",
        "windows backup",
        "windows web experience pack",
        "windows package manager source",
        "windows app runtime",
        "windows application compatibility",
        "winappruntime.",
        "microsoft edge",
        "microsoft store",
        "microsoft photos",
        "microsoft clipchamp",
        "microsoft copilot",
        "microsoft onedrive",
        "microsoft tips",
        "microsoft people",
        "microsoft sticky notes",
        "microsoft to do",
        "app installer",
        "game bar",
        "game speech window",
        "xbox",
        "snipping tool",
        "phone link",
        "quick assist",
        "feedback hub",
        "get help",
        "av1 video extension",
        "avc encoder video extension",
        "heif image extension",
        "hevc video extension",
        "mpeg-2 video extension",
        "raw image extension",
        "vp9 video extension",
        "web media extension",
        "webp image extension",
        "microsoft paint",
        "paint 3d",
    ];

    private static readonly HashSet<string> WindowsBuiltInExactNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "paint",
    };

    /// <summary>
    /// Classifies whether an installed package is a Windows built-in / inbox OS application or system component,
    /// versus a user-installed application or CLI package.
    /// </summary>
    public static bool IsWindowsBuiltInApp(string? manager, string? id, string? name, string? source = null)
    {
        var mgr = PackageManagerHubService.NormalizeManager(manager);
        if (!string.Equals(mgr, PackageManagerHubService.ManagerWinget, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rawId = (id ?? string.Empty).Trim();
        var rawName = (name ?? string.Empty).Trim();
        var lowerId = rawId.ToLowerInvariant();
        var lowerName = rawName.ToLowerInvariant();

        // Normalize MSIX package identity prefix for matching (e.g. "MSIX\Microsoft.WindowsNotepad_..." -> "microsoft.windowsnotepad")
        var normalizedId = lowerId;
        var isMsix = false;
        if (lowerId.StartsWith(@"msix\", StringComparison.Ordinal))
        {
            isMsix = true;
            var rest = lowerId[5..];
            var underscore = rest.IndexOf('_');
            normalizedId = underscore > 0 ? rest[..underscore] : rest;
        }

        // Explicit exceptions: developer & productivity Microsoft apps installed by users stay in User Apps.
        foreach (var userPrefix in UserMicrosoftIdPrefixes)
        {
            if (normalizedId.StartsWith(userPrefix, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (lowerId.StartsWith(@"arp\", StringComparison.Ordinal))
        {
            // ARP registry entries are Win32 user/dev installers unless explicitly an OS built-in browser/component.
            return lowerName is "microsoft edge" or "microsoft edge webview2 runtime" or "microsoft onedrive";
        }

        // Microsoft-published MSIX system & inbox packages
        if (isMsix &&
            (normalizedId.StartsWith("microsoft.", StringComparison.Ordinal) ||
             normalizedId.StartsWith("microsoftwindows.", StringComparison.Ordinal) ||
             normalizedId.StartsWith("microsoftcorporationii.", StringComparison.Ordinal) ||
             normalizedId.StartsWith("windows.", StringComparison.Ordinal) ||
             normalizedId.StartsWith("clipchamp.", StringComparison.Ordinal)))
        {
            return true;
        }

        foreach (var builtInPrefix in WindowsBuiltInIdPrefixes)
        {
            if (normalizedId.StartsWith(builtInPrefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        // Match known inbox names (covers Microsoft Store 9N/9P IDs and localized/MSIX entries)
        if (WindowsBuiltInExactNames.Contains(lowerName))
        {
            return true;
        }

        foreach (var namePrefix in WindowsBuiltInNamePrefixes)
        {
            if (lowerName == namePrefix ||
                lowerName.StartsWith(namePrefix + " ", StringComparison.Ordinal) ||
                lowerName.StartsWith(namePrefix + "-", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record CachedPackageDetails(PackageDetails Details, DateTimeOffset CachedAt);

    private const int MaxDetailsCacheEntries = 200;
    private static readonly TimeSpan DetailsCacheTtl = TimeSpan.FromMinutes(15);
    private static readonly ConcurrentDictionary<string, CachedPackageDetails> DetailsCache = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<WingetEnvStatus> CheckEnvironmentAsync(CancellationToken ct = default)
    {
        var isAdmin = ToolsService.IsProcessElevated();
        var exe = ToolsService.FindWingetExe();
        if (string.IsNullOrEmpty(exe))
        {
            return new WingetEnvStatus(false, string.Empty, string.Empty, isAdmin);
        }

        var ver = string.Empty;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
            var (exitCode, stdout, _) = await RunUtf8CaptureAsync(exe, ["--version"], timeoutCts.Token).ConfigureAwait(false);
            if (exitCode == 0)
            {
                ver = stdout.Trim();
            }
        }
        catch
        {
            // Ignore transient version check errors.
        }

        return new WingetEnvStatus(true, ver, exe, isAdmin);
    }

    public static void RestartAsAdmin()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
        {
            throw new InvalidOperationException("Cannot resolve current executable path.");
        }

        Process.Start(new ProcessStartInfo(exe)
        {
            Arguments = "--elevated-wait",
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
        });
    }

    public static async Task InstallWingetAsync(
        string cacheDir,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct = default)
    {
        log?.Invoke("INFO",
            "Downloading official Microsoft App Installer (winget) bundle...",
            "Mengunduh paket resmi Microsoft App Installer (winget)...");

        var bundlePath = await ArchiveService.DownloadFileAsync(
            WingetMsixBundleUrl,
            cacheDir,
            onProgress,
            log,
            ct).ConfigureAwait(false);

        var psCmd = $"Add-AppxPackage -Path '{bundlePath.Replace("'", "''")}'";
        log?.Invoke("CMD",
            "powershell Add-AppxPackage Microsoft.DesktopAppInstaller.msixbundle",
            "powershell Add-AppxPackage Microsoft.DesktopAppInstaller.msixbundle");

        await ToolsService.RunStreamingCommandAsync(
            "powershell.exe",
            ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", psCmd],
            null,
            log,
            ct).ConfigureAwait(false);
    }

    public static async Task<(Dictionary<string, WingetTableRow> ById, Dictionary<string, WingetTableRow> ByName, List<WingetTableRow> Rows)>
        QueryInstalledEntriesAsync(CancellationToken ct = default)
    {
        var byId = new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, WingetTableRow>(StringComparer.OrdinalIgnoreCase);

        var exe = ToolsService.FindWingetExe();
        if (string.IsNullOrEmpty(exe))
        {
            return (byId, byName, []);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));

        var (exitCode, stdout, stderr) = await RunUtf8CaptureAsync(exe, ["list", "--accept-source-agreements", "--disable-interactivity"], timeoutCts.Token).ConfigureAwait(false);
        var rows = ParseWingetTable(stdout + "\n" + stderr);
        if (rows.Count == 0 && exitCode != 0)
        {
            return (byId, byName, []);
        }

        foreach (var r in rows)
        {
            var idKey = r.Id.Trim();
            if (!string.IsNullOrEmpty(idKey))
            {
                if (!byId.TryGetValue(idKey, out var existing) ||
                    (string.IsNullOrEmpty(existing.Available) && !string.IsNullOrEmpty(r.Available)))
                {
                    byId[idKey] = r;
                }
            }

            var nameKey = r.Name.Trim();
            if (!string.IsNullOrEmpty(nameKey))
            {
                byName.TryAdd(nameKey, r);
            }
        }

        return (byId, byName, rows);
    }

    public static async Task<List<WingetTableRow>> SearchWingetAsync(string query, CancellationToken ct = default)
    {
        var q = (query ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
        {
            return [];
        }

        var exe = ToolsService.FindWingetExe();
        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException("winget.exe not found");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));

        var (exitCode, stdout, stderr) = await RunUtf8CaptureAsync(
            exe,
            ["search", q, "--accept-source-agreements", "--disable-interactivity"],
            timeoutCts.Token).ConfigureAwait(false);

        var combined = stdout + "\n" + stderr;
        var rows = ParseWingetTable(combined);
        if (rows.Count == 0 && exitCode != 0)
        {
            var cleaned = CleanTerminalFrames(combined);
            if (cleaned.Contains("no package found", StringComparison.OrdinalIgnoreCase))
            {
                return [];
            }
            throw new InvalidOperationException($"winget search error (exit {exitCode})");
        }

        if (rows.Count > 30)
        {
            rows.RemoveRange(30, rows.Count - 30);
        }
        return rows;
    }

    public static async Task RunEssentialActionAsync(
        EssentialApp app,
        string mode,
        string? version,
        long expectedSize,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct = default)
    {
        var exe = ToolsService.FindWingetExe();
        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException("winget.exe is not installed on this Windows system");
        }

        var normMode = (mode ?? "install").Trim().ToLowerInvariant();
        var args = normMode switch
        {
            "update" => new List<string> { "upgrade", "--id", app.WingetId, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" },
            "uninstall" => new List<string> { "uninstall", "--id", app.WingetId, "-e", "--silent", "--accept-source-agreements", "--disable-interactivity" },
            "fix" => new List<string> { "install", "--id", app.WingetId, "-e", "--force", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" },
            _ => new List<string> { "install", "--id", app.WingetId, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" },
        };

        if (!string.IsNullOrWhiteSpace(app.Source))
        {
            args.AddRange(["--source", app.Source.Trim()]);
        }
        if (normMode is not ("update" or "uninstall") &&
            !string.IsNullOrWhiteSpace(version) &&
            !string.Equals(version.Trim(), "latest", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(["-v", version.Trim()]);
        }

        var cmdLine = "winget " + string.Join(' ', args);
        log?.Invoke("CMD", cmdLine, cmdLine);

        var sawUnknownVersionHint = false;
        BiLogger wrappedLog = (level, en, idMsg) =>
        {
            if (!sawUnknownVersionHint &&
                (en.Contains("--include-unknown", StringComparison.OrdinalIgnoreCase) ||
                 en.Contains("version number cannot be determined", StringComparison.OrdinalIgnoreCase)))
            {
                sawUnknownVersionHint = true;
            }
            log?.Invoke(level, en, idMsg);
        };

        try
        {
            await ExecWingetActionAsync(exe, args, app.Name, expectedSize, wrappedLog, onProgress, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (normMode == "update" && IsWingetUnknownVersionError(ex) && sawUnknownVersionHint)
        {
            var retryArgs = new List<string>(args);
            if (!retryArgs.Contains("--include-unknown", StringComparer.OrdinalIgnoreCase))
            {
                retryArgs.Add("--include-unknown");
            }
            var retryCmd = "winget " + string.Join(' ', retryArgs);
            log?.Invoke("WARN",
                $"{app.Name} has an unknown installed version in Winget (0x8A15002B), retrying with --include-unknown...",
                $"{app.Name} memiliki versi terpasang tidak terbaca di Winget (0x8A15002B), mencoba ulang dengan --include-unknown...");
            log?.Invoke("CMD", retryCmd, retryCmd);
            await ExecWingetActionAsync(exe, retryArgs, app.Name, expectedSize, log, onProgress, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (normMode == "update" && IsWingetNoInstalledMatchError(ex))
        {
            var fallbackArgs = new List<string> { "install" };
            fallbackArgs.AddRange(args.Skip(1));
            var fbCmd = "winget " + string.Join(' ', fallbackArgs);
            log?.Invoke("WARN",
                $"{app.Name} not linked in Winget upgrade index (0x8a150014), switching to winget install...",
                $"{app.Name} tidak tertaut di indeks upgrade Winget (0x8a150014), beralih ke winget install...");
            log?.Invoke("CMD", fbCmd, fbCmd);
            await ExecWingetActionAsync(exe, fallbackArgs, app.Name, expectedSize, log, onProgress, ct).ConfigureAwait(false);
        }
    }

    private static async Task ExecWingetActionAsync(
        string exe,
        IReadOnlyList<string> args,
        string detailName,
        long expectedSize,
        BiLogger? log,
        Action<ProgressEvent>? onProgress,
        CancellationToken ct)
    {
        if (onProgress is not null)
        {
            try
            {
                await ConPtyRunner.RunWithConPtyAsync(detailName, expectedSize, log, onProgress, exe, args, ct).ConfigureAwait(false);
                return;
            }
            catch (ConPtyLaunchException)
            {
                // Fall back to standard pipe streaming if ConPTY creation failed.
            }
        }

        await RunWingetStreamingAsync(exe, args, log, ct).ConfigureAwait(false);
    }

    private static async Task RunWingetStreamingAsync(string exe, IReadOnlyList<string> args, BiLogger? log, CancellationToken ct)
    {
        var si = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args)
        {
            si.ArgumentList.Add(a);
        }

        using var proc = new Process { StartInfo = si };
        if (!proc.Start())
        {
            throw new InvalidOperationException($"Failed starting {Path.GetFileName(exe)}");
        }

        async Task PumpAsync(StreamReader reader, bool isStderr)
        {
            while (true)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;
                var crIdx = line.LastIndexOf('\r');
                var cleaned = ConPtyRunner.StripAnsi(crIdx >= 0 ? line[(crIdx + 1)..] : line).Trim();
                if (ConPtyRunner.IsMeaningfulWingetLine(cleaned))
                {
                    var level = isStderr ? ToolsService.ClassifyStderrLogLevel(cleaned) : "STDOUT";
                    log?.Invoke(level, cleaned, cleaned);
                }
            }
        }

        var t1 = PumpAsync(proc.StandardOutput, isStderr: false);
        var t2 = PumpAsync(proc.StandardError, isStderr: true);

        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(t1, t2).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw;
        }

        if (proc.ExitCode != 0)
        {
            throw new WingetExitException(proc.ExitCode, $"winget exited with code {proc.ExitCode} (0x{unchecked((uint)proc.ExitCode):X})");
        }
    }

    public static bool IsWingetNoInstalledMatchError(Exception? ex)
    {
        if (ex is null) return false;
        if (ex is WingetExitException wex && unchecked((uint)wex.ExitCode) == 0x8A150014)
        {
            return true;
        }
        var upper = ex.Message.ToUpperInvariant();
        return upper.Contains("8A150014", StringComparison.Ordinal) ||
               upper.Contains("-1978335212", StringComparison.Ordinal) ||
               upper.Contains("2316632084", StringComparison.Ordinal);
    }

    public static bool IsWingetUnknownVersionError(Exception? ex)
    {
        if (ex is null) return false;
        if (ex is WingetExitException wex && unchecked((uint)wex.ExitCode) == 0x8A15002B)
        {
            return true;
        }
        var upper = ex.Message.ToUpperInvariant();
        return upper.Contains("8A15002B", StringComparison.Ordinal) ||
               upper.Contains("-1978335189", StringComparison.Ordinal) ||
               upper.Contains("2316632107", StringComparison.Ordinal);
    }

    public static List<WingetTableRow> ParseWingetTable(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var rawLines = raw.Replace("\r\n", "\n").Split('\n');
        var lines = new List<string>(rawLines.Length);
        foreach (var rl in rawLines)
        {
            var crIdx = rl.LastIndexOf('\r');
            lines.Add(crIdx >= 0 ? rl[(crIdx + 1)..] : rl);
        }

        var headerIdx = -1;
        List<(string Name, int Start)>? cols = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("Name", StringComparison.Ordinal) &&
                trimmed.Contains("Id", StringComparison.Ordinal) &&
                trimmed.Contains("Version", StringComparison.Ordinal))
            {
                if (i + 1 < lines.Count && lines[i + 1].Trim().StartsWith("---", StringComparison.Ordinal))
                {
                    headerIdx = i;
                    cols = DetectColumns(lines[i]);
                    break;
                }
            }
        }

        if (headerIdx < 0 || cols is null || cols.Count < 3)
        {
            for (var i = 1; i < lines.Count; i++)
            {
                var sepTrimmed = lines[i].Trim();
                if (sepTrimmed.Length >= 10 && sepTrimmed.All(c => c == '-'))
                {
                    var posCols = DetectPositionalColumns(lines[i - 1]);
                    if (posCols.Count >= 3)
                    {
                        headerIdx = i - 1;
                        cols = posCols;
                        break;
                    }
                }
            }
        }

        if (headerIdx < 0 || cols is null || cols.Count < 3)
        {
            return [];
        }

        var rows = new List<WingetTableRow>();
        for (var i = headerIdx + 2; i < lines.Count; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) ||
                trimmed.EndsWith("upgrades available.", StringComparison.OrdinalIgnoreCase) ||
                (trimmed.StartsWith('<') && trimmed.Contains("truncated", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            var row = SliceRowByColumns(line, cols);
            if (!string.IsNullOrEmpty(row.Id) && !string.IsNullOrEmpty(row.Name))
            {
                rows.Add(row);
            }
        }
        return rows;
    }

    private static List<(string Name, int Start)> DetectPositionalColumns(string headerLine)
    {
        if (string.IsNullOrWhiteSpace(headerLine))
        {
            return [];
        }

        static List<int> FindStarts(string line, int minGapSpaces)
        {
            var starts = new List<int>();
            var i = 0;
            while (i < line.Length && line[i] == ' ')
            {
                i++;
            }
            if (i < line.Length)
            {
                starts.Add(i);
            }

            while (i < line.Length)
            {
                if (line[i] != ' ')
                {
                    i++;
                    continue;
                }
                var spaceStart = i;
                while (i < line.Length && line[i] == ' ')
                {
                    i++;
                }
                if (i < line.Length && (i - spaceStart) >= minGapSpaces)
                {
                    starts.Add(i);
                }
            }
            return starts;
        }

        var starts = FindStarts(headerLine, minGapSpaces: 2);
        if (starts.Count < 3)
        {
            starts = FindStarts(headerLine, minGapSpaces: 1);
        }
        if (starts.Count < 3)
        {
            return [];
        }

        var cols = new List<(string Name, int Start)>(starts.Count)
        {
            ("Name", starts[0]),
            ("Id", starts[1]),
            ("Version", starts[2]),
        };

        if (starts.Count == 4)
        {
            cols.Add(("Source", starts[3]));
        }
        else if (starts.Count == 5)
        {
            cols.Add(("Available", starts[3]));
            cols.Add(("Source", starts[4]));
        }
        else if (starts.Count >= 6)
        {
            cols.Add(("Available", starts[3]));
            cols.Add(("Match", starts[4]));
            cols.Add(("Source", starts[5]));
        }

        return cols;
    }

    private static List<(string Name, int Start)> DetectColumns(string headerLine)
    {
        string[] candidates = ["Name", "Id", "Version", "Available", "Match", "Source"];
        var cols = new List<(string Name, int Start)>(candidates.Length);
        foreach (var colName in candidates)
        {
            var idx = FindColumnHeaderIndex(headerLine, colName);
            if (idx >= 0)
            {
                cols.Add((colName, idx));
            }
        }
        return cols;
    }

    private static int FindColumnHeaderIndex(string line, string header)
    {
        var offset = 0;
        while (true)
        {
            var pos = line.IndexOf(header, offset, StringComparison.Ordinal);
            if (pos < 0)
            {
                return -1;
            }
            var leftOk = pos == 0 || line[pos - 1] == ' ';
            var end = pos + header.Length;
            var rightOk = end == line.Length || line[end] == ' ';
            if (leftOk && rightOk)
            {
                return pos;
            }
            offset = pos + header.Length;
        }
    }

    private static WingetTableRow SliceRowByColumns(string line, List<(string Name, int Start)> cols)
    {
        var row = new WingetTableRow();
        for (var i = 0; i < cols.Count; i++)
        {
            var (name, start) = cols[i];
            if (start >= line.Length)
            {
                continue;
            }
            var end = line.Length;
            if (i + 1 < cols.Count && cols[i + 1].Start < end)
            {
                end = cols[i + 1].Start;
            }
            var val = line[start..end].Trim();
            switch (name)
            {
                case "Name": row.Name = val; break;
                case "Id": row.Id = val; break;
                case "Version": row.Version = val; break;
                case "Available": row.Available = val; break;
                case "Match": row.Match = val; break;
                case "Source": row.Source = val; break;
            }
        }
        return row;
    }

    public static bool IsManageableWingetId(string? id)
    {
        var trimmed = (id ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }
        return !trimmed.StartsWith(@"ARP\", StringComparison.OrdinalIgnoreCase) &&
               !trimmed.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task WingetPinAddAsync(string wingetId, string? source, BiLogger? log, CancellationToken ct = default)
    {
        if (!IsManageableWingetId(wingetId))
        {
            return;
        }
        var exe = ToolsService.FindWingetExe();
        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException("winget.exe not found");
        }

        var args = new List<string> { "pin", "add", "--id", wingetId.Trim(), "-e", "--blocking", "--accept-source-agreements", "--disable-interactivity" };
        var src = (source ?? string.Empty).Trim().ToLowerInvariant();
        if (src is "winget" or "msstore")
        {
            args.AddRange(["--source", src]);
        }

        var cmdStr = "winget " + string.Join(' ', args);
        log?.Invoke("CMD", cmdStr, cmdStr);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
        var (exitCode, stdout, stderr) = await RunUtf8CaptureAsync(exe, args, timeoutCts.Token).ConfigureAwait(false);
        if (exitCode != 0)
        {
            var txt = CleanTerminalFrames(stdout + "\n" + stderr);
            if (txt.Contains("already", StringComparison.OrdinalIgnoreCase) &&
                txt.Contains("pin", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            throw new InvalidOperationException($"winget pin add failed ({exitCode}): {txt}");
        }
    }

    public static async Task WingetPinRemoveAsync(string wingetId, string? source, BiLogger? log, CancellationToken ct = default)
    {
        if (!IsManageableWingetId(wingetId))
        {
            return;
        }
        var exe = ToolsService.FindWingetExe();
        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException("winget.exe not found");
        }

        var args = new List<string> { "pin", "remove", "--id", wingetId.Trim(), "-e", "--accept-source-agreements", "--disable-interactivity" };
        var src = (source ?? string.Empty).Trim().ToLowerInvariant();
        if (src is "winget" or "msstore")
        {
            args.AddRange(["--source", src]);
        }

        var cmdStr = "winget " + string.Join(' ', args);
        log?.Invoke("CMD", cmdStr, cmdStr);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
        var (exitCode, stdout, stderr) = await RunUtf8CaptureAsync(exe, args, timeoutCts.Token).ConfigureAwait(false);
        if (exitCode != 0)
        {
            var txt = CleanTerminalFrames(stdout + "\n" + stderr);
            if (txt.Contains("not pinned", StringComparison.OrdinalIgnoreCase) ||
                txt.Contains("no pin", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            throw new InvalidOperationException($"winget pin remove failed ({exitCode}): {txt}");
        }
    }

    public static async Task<PackageDetails> ShowPackageDetailsAsync(
        string wingetId,
        string? source,
        bool probeInstallerSize = true,
        CancellationToken ct = default)
    {
        var id = (wingetId ?? string.Empty).Trim();
        var src = (source ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(id))
        {
            throw new ArgumentException("Empty winget ID.", nameof(wingetId));
        }

        var cacheKey = $"{id.ToLowerInvariant()}|{src}";
        if (DetailsCache.TryGetValue(cacheKey, out var entry) &&
            (DateTimeOffset.UtcNow - entry.CachedAt) <= DetailsCacheTtl)
        {
            var copy = ClonePackageDetails(entry.Details);
            if (probeInstallerSize && !string.IsNullOrEmpty(copy.InstallerUrl) && copy.InstallerSize <= 0)
            {
                var probedSize = await SizeProbeService.ProbeUrlSizeAsync(copy.InstallerUrl, ct).ConfigureAwait(false);
                if (probedSize > 0)
                {
                    copy.InstallerSize = probedSize;
                    var updatedCopy = ClonePackageDetails(copy);
                    DetailsCache[cacheKey] = new CachedPackageDetails(updatedCopy, entry.CachedAt);
                }
            }
            return copy;
        }

        var exe = ToolsService.FindWingetExe();
        if (string.IsNullOrEmpty(exe))
        {
            throw new FileNotFoundException("winget.exe not found");
        }

        var args = new List<string> { "show", "--id", id, "-e", "--accept-source-agreements", "--disable-interactivity" };
        if (src is "winget" or "msstore")
        {
            args.AddRange(["--source", src]);
        }

        int exitCode;
        string stdout;
        string stderr;
        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
            (exitCode, stdout, stderr) = await RunUtf8CaptureAsync(exe, args, timeoutCts.Token).ConfigureAwait(false);
        }

        var rawText = stdout + "\n" + stderr;
        if (exitCode != 0 && !rawText.Contains("Found ", StringComparison.Ordinal) && !string.IsNullOrEmpty(src))
        {
            using var fallbackCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            fallbackCts.CancelAfter(TimeSpan.FromSeconds(12));
            var (exit2, out2, err2) = await RunUtf8CaptureAsync(
                exe,
                ["show", "--id", id, "-e", "--accept-source-agreements", "--disable-interactivity"],
                fallbackCts.Token).ConfigureAwait(false);
            if (exit2 == 0)
            {
                rawText = out2 + "\n" + err2;
                exitCode = 0;
            }
        }

        var det = ParseWingetShowOutput(rawText, id, src);
        if (!det.Loaded && exitCode != 0)
        {
            throw new InvalidOperationException($"winget show failed for {id} (exit {exitCode})");
        }

        if (probeInstallerSize && !string.IsNullOrEmpty(det.InstallerUrl))
        {
            det.InstallerSize = await SizeProbeService.ProbeUrlSizeAsync(det.InstallerUrl, ct).ConfigureAwait(false);
        }
        if (string.IsNullOrEmpty(det.IconUrl))
        {
            det.IconUrl = IconDatabaseService.Default.Lookup("winget", det.Id, det.Name).Icon;
        }

        PruneDetailsCacheIfNeeded();
        DetailsCache[cacheKey] = new CachedPackageDetails(ClonePackageDetails(det), DateTimeOffset.UtcNow);
        return det;
    }

    private static void PruneDetailsCacheIfNeeded()
    {
        if (DetailsCache.Count < MaxDetailsCacheEntries)
        {
            return;
        }
        var now = DateTimeOffset.UtcNow;
        foreach (var kv in DetailsCache)
        {
            if ((now - kv.Value.CachedAt) > DetailsCacheTtl)
            {
                DetailsCache.TryRemove(kv.Key, out _);
            }
        }
        if (DetailsCache.Count >= MaxDetailsCacheEntries)
        {
            foreach (var oldKey in DetailsCache.OrderBy(k => k.Value.CachedAt).Take(DetailsCache.Count - MaxDetailsCacheEntries + 1).Select(k => k.Key).ToList())
            {
                DetailsCache.TryRemove(oldKey, out _);
            }
        }
    }

    private static PackageDetails ClonePackageDetails(PackageDetails src) => new()
    {
        Manager = src.Manager,
        Id = src.Id,
        Name = src.Name,
        Version = src.Version,
        Source = src.Source,
        Publisher = src.Publisher,
        PublisherUrl = src.PublisherUrl,
        Author = src.Author,
        Moniker = src.Moniker,
        Description = src.Description,
        Homepage = src.Homepage,
        License = src.License,
        LicenseUrl = src.LicenseUrl,
        ReleaseDate = src.ReleaseDate,
        ReleaseNotesUrl = src.ReleaseNotesUrl,
        InstallerType = src.InstallerType,
        InstallerUrl = src.InstallerUrl,
        InstallerSize = src.InstallerSize,
        InstallerSha256 = src.InstallerSha256,
        DownloadCount = src.DownloadCount,
        Tags = [.. src.Tags],
        IconUrl = src.IconUrl,
        Loaded = src.Loaded,
    };

    public static PackageDetails ParseWingetShowOutput(string? raw, string fallbackId, string fallbackSource)
    {
        var det = new PackageDetails
        {
            Manager = "winget",
            Id = fallbackId,
            Source = fallbackSource,
        };

        if (string.IsNullOrWhiteSpace(raw))
        {
            return det;
        }

        var lines = raw.Replace("\r\n", "\n").Split('\n');
        var section = string.Empty;
        var descLines = new List<string>();

        foreach (var lineItem in lines)
        {
            var rawLine = lineItem;
            var crIdx = rawLine.LastIndexOf('\r');
            if (crIdx >= 0)
            {
                rawLine = rawLine[(crIdx + 1)..];
            }
            var trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                if (section == "description" && descLines.Count > 0)
                {
                    descLines.Add(string.Empty);
                }
                continue;
            }

            if (trimmed.StartsWith("Found ", StringComparison.Ordinal) ||
                (!string.IsNullOrWhiteSpace(fallbackId) &&
                 trimmed.EndsWith($"[{fallbackId}]", StringComparison.OrdinalIgnoreCase) &&
                 !trimmed.StartsWith("No ", StringComparison.OrdinalIgnoreCase)))
            {
                det.Loaded = true;
                var rest = trimmed.StartsWith("Found ", StringComparison.Ordinal)
                    ? trimmed["Found ".Length..]
                    : trimmed;
                var sp = rest.IndexOf(' ');
                if (!trimmed.StartsWith("Found ", StringComparison.Ordinal) && sp > 0)
                {
                    rest = rest[(sp + 1)..];
                }
                var lb = rest.LastIndexOf('[');
                if (lb >= 0 && rest.EndsWith(']'))
                {
                    var parsedId = rest[(lb + 1)..^1].Trim();
                    if (!string.IsNullOrEmpty(parsedId))
                    {
                        det.Id = parsedId;
                    }
                    det.Name = rest[..lb].Trim();
                }
                else
                {
                    det.Name = rest.Trim();
                }
                continue;
            }

            var isIndented = rawLine.StartsWith(' ') || rawLine.StartsWith('\t');
            if (isIndented)
            {
                switch (section)
                {
                    case "description":
                        descLines.Add(trimmed);
                        continue;
                    case "tags":
                        det.Tags.Add(trimmed);
                        continue;
                    case "release_notes":
                        continue;
                    case "installer":
                        if (TrySplitKv(trimmed, out var ik, out var iv))
                        {
                            AssignInstallerField(det, ik, iv);
                        }
                        continue;
                    case "agreements":
                    case "documentation":
                        if (TrySplitKv(trimmed, out var ak, out var av) &&
                            string.Equals(ak, "Category", StringComparison.OrdinalIgnoreCase) &&
                            det.InstallerType == "msstore" &&
                            det.Tags.Count == 0)
                        {
                            det.Tags.Add(av);
                        }
                        continue;
                }
            }

            section = string.Empty;
            if (!TrySplitKv(trimmed, out var key, out var val))
            {
                continue;
            }

            switch (key.ToLowerInvariant())
            {
                case "version": det.Loaded = true; det.Version = CleanInstalledVersion(val); break;
                case "publisher": det.Loaded = true; det.Publisher = val; break;
                case "publisher url": det.Loaded = true; det.PublisherUrl = val; break;
                case "author": det.Loaded = true; det.Author = val; break;
                case "moniker": det.Loaded = true; det.Moniker = val; break;
                case "homepage": det.Loaded = true; det.Homepage = val; break;
                case "license": det.Loaded = true; det.License = val; break;
                case "license url": det.Loaded = true; det.LicenseUrl = val; break;
                case "release notes url": det.Loaded = true; det.ReleaseNotesUrl = val; break;
                case "release date": det.Loaded = true; det.ReleaseDate = val; break;
                case "description":
                    det.Loaded = true;
                    section = "description";
                    if (!string.IsNullOrEmpty(val))
                    {
                        descLines.Add(val);
                    }
                    break;
                case "tags":
                    det.Loaded = true;
                    section = "tags";
                    break;
                case "release notes":
                    det.Loaded = true;
                    section = "release_notes";
                    break;
                case "installer":
                    det.Loaded = true;
                    section = "installer";
                    break;
                case "documentation":
                    det.Loaded = true;
                    section = "documentation";
                    break;
                case "agreements":
                    det.Loaded = true;
                    section = "agreements";
                    break;
            }
        }

        det.Description = string.Join("\n", descLines).Trim();
        if (string.IsNullOrEmpty(det.Source))
        {
            det.Source = det.InstallerType == "msstore" ? "msstore" : "winget";
        }
        return det;
    }

    private static bool TrySplitKv(string line, out string key, out string val)
    {
        var colon = line.IndexOf(':');
        if (colon <= 0)
        {
            key = string.Empty;
            val = string.Empty;
            return false;
        }
        key = line[..colon].Trim();
        val = line[(colon + 1)..].Trim();
        return true;
    }

    private static void AssignInstallerField(PackageDetails det, string key, string val)
    {
        switch (key.ToLowerInvariant())
        {
            case "installer type": det.InstallerType = val; break;
            case "installer url": det.InstallerUrl = val; break;
            case "installer sha256": det.InstallerSha256 = val; break;
            case "release date": det.ReleaseDate = val; break;
            case "release notes url":
                if (string.IsNullOrEmpty(det.ReleaseNotesUrl))
                {
                    det.ReleaseNotesUrl = val;
                }
                break;
        }
    }

    public static List<RegistryAppEntry> QueryRegistryUninstallApps()
    {
        (RegistryKey Root, string Path)[] locations =
        [
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        ];

        var entries = new List<RegistryAppEntry>();
        var indexByDedup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var (root, path) in locations)
        {
            try
            {
                using var k = root.OpenSubKey(path, writable: false);
                if (k is null) continue;
                foreach (var subName in k.GetSubKeyNames())
                {
                    try
                    {
                        using var sk = k.OpenSubKey(subName, writable: false);
                        if (sk is null) continue;
                        if (sk.GetValue("SystemComponent") is int sysComp && sysComp == 1)
                        {
                            continue;
                        }
                        var dispName = (sk.GetValue("DisplayName") as string)?.Trim();
                        if (string.IsNullOrWhiteSpace(dispName))
                        {
                            continue;
                        }
                        var dispVer = CleanInstalledVersion(sk.GetValue("DisplayVersion") as string);
                        var pub = (sk.GetValue("Publisher") as string)?.Trim() ?? string.Empty;
                        var dispIcon = (sk.GetValue("DisplayIcon") as string)?.Trim() ?? string.Empty;
                        var installLoc = (sk.GetValue("InstallLocation") as string)?.Trim() ?? string.Empty;
                        var dedupKey = $"{dispName}|{dispVer}";

                        var entry = new RegistryAppEntry(dispName, dispVer, pub, subName, dispIcon, installLoc);
                        if (indexByDedup.TryGetValue(dedupKey, out var existingIdx))
                        {
                            var existing = entries[existingIdx];
                            if (string.IsNullOrEmpty(existing.DisplayIcon) && !string.IsNullOrEmpty(dispIcon))
                            {
                                entries[existingIdx] = entry;
                            }
                            else if (string.IsNullOrEmpty(existing.InstallLocation) && !string.IsNullOrEmpty(installLoc))
                            {
                                entries[existingIdx] = existing with { InstallLocation = installLoc };
                            }
                        }
                        else
                        {
                            indexByDedup[dedupKey] = entries.Count;
                            entries.Add(entry);
                        }
                    }
                    catch
                    {
                        // Skip unreadable subkey.
                    }
                }
            }
            catch
            {
                // Skip inaccessible registry hive.
            }
        }

        return entries;
    }

    public static string CleanInstalledVersion(string? raw)
    {
        var v = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(v) || string.Equals(v, "unknown", StringComparison.OrdinalIgnoreCase) || v == "-")
        {
            return string.Empty;
        }
        return v;
    }

    /// <summary>
    /// Resolves Winget rows whose ARP DisplayVersion is empty ("Unknown") by inspecting matching
    /// Windows Registry entries and their primary executable's FileVersionInfo metadata.
    /// Clears false-positive Available versions when the probed version is already up to date.
    /// </summary>
    public static void EnrichUnknownVersionsFromRegistry(
        IReadOnlyList<WingetTableRow> rows,
        IReadOnlyList<RegistryAppEntry> regApps,
        Func<string, string?>? fileVersionReader = null,
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? directoryExeEnumerator = null)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var readVer = fileVersionReader ?? ReadExeVersionDefault;
        var exists = fileExists ?? File.Exists;
        var enumExes = directoryExeEnumerator ?? EnumerateDirectoryExesDefault;

        foreach (var row in rows)
        {
            var cleaned = CleanInstalledVersion(row.Version);
            if (!string.IsNullOrEmpty(cleaned))
            {
                continue;
            }

            // Never leak literal "Unknown" or "-" into UI ViewModels.
            row.Version = string.Empty;

            if (regApps.Count == 0 || !IsManageableWingetId(row.Id))
            {
                continue;
            }

            var probe = new EssentialApp
            {
                Id = row.Id,
                Name = row.Name,
                WingetId = row.Id,
                Source = row.Source,
            };
            var rule = BuildAliasRule(probe);

            string resolvedRaw = string.Empty;
            foreach (var entry in regApps)
            {
                if (!MatchesCandidateName(entry.DisplayName, entry.Publisher, row.Name, rule))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(entry.DisplayVersion))
                {
                    resolvedRaw = entry.DisplayVersion;
                    break;
                }

                var exeVer = TryProbeRegistryEntryExeVersion(entry, row.Id, row.Name, readVer, exists, enumExes);
                if (!string.IsNullOrEmpty(exeVer))
                {
                    resolvedRaw = exeVer;
                    break;
                }
            }

            if (string.IsNullOrEmpty(resolvedRaw))
            {
                continue;
            }

            var normalized = NormalizeProbedVersionForWinget(row.Id, resolvedRaw, row.Available);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            row.Version = normalized;
            if (!string.IsNullOrWhiteSpace(row.Available) &&
                PathManagerService.CompareSemver(normalized, row.Available) >= 0)
            {
                row.Available = string.Empty;
            }
        }
    }

    public static string NormalizeProbedVersionForWinget(string? wingetId, string? rawProbed, string? availableVer)
    {
        var v = CleanInstalledVersion(rawProbed);
        if (string.IsNullOrEmpty(v))
        {
            return string.Empty;
        }

        if (v.StartsWith('v') || v.StartsWith('V'))
        {
            v = v[1..].Trim();
        }
        if (string.IsNullOrEmpty(v) || v == "0.0.0.0" || v == "0.0")
        {
            return string.Empty;
        }

        var id = (wingetId ?? string.Empty).Trim();
        var avail = (availableVer ?? string.Empty).Trim();

        // Handle pure integer build numbers (e.g. Sublime Text 4 sublime_text.exe reports "4215" while Winget uses "4.0.0.421500").
        if (v.Length >= 3 && v.All(char.IsDigit))
        {
            if (string.Equals(id, "SublimeHQ.SublimeText.4", StringComparison.OrdinalIgnoreCase))
            {
                return $"4.0.0.{v}00";
            }

            if (!string.IsNullOrEmpty(avail))
            {
                var parts = avail.Split('.');
                if (parts.Length >= 2)
                {
                    var last = parts[^1];
                    if (last.All(char.IsDigit))
                    {
                        var prefix = string.Join('.', parts[..^1]);
                        if (last.Length == v.Length + 2 && last.EndsWith("00", StringComparison.Ordinal))
                        {
                            return $"{prefix}.{v}00";
                        }
                        if (last.Length == v.Length)
                        {
                            return $"{prefix}.{v}";
                        }
                    }
                }
            }

            return v;
        }

        // Reject non-version strings (must start with a digit).
        if (!char.IsDigit(v[0]))
        {
            return string.Empty;
        }

        return v;
    }

    private static string TryProbeRegistryEntryExeVersion(
        RegistryAppEntry entry,
        string wingetId,
        string appName,
        Func<string, string?> readVer,
        Func<string, bool> exists,
        Func<string, IEnumerable<string>> enumExes)
    {
        var iconExe = ExtractIconExePath(entry.DisplayIcon);
        if (!string.IsNullOrEmpty(iconExe) && exists(iconExe))
        {
            var v = CleanInstalledVersion(readVer(iconExe));
            if (!string.IsNullOrEmpty(v) && v != "0.0.0.0")
            {
                return v;
            }
        }

        var installLoc = (entry.InstallLocation ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrEmpty(installLoc))
        {
            return string.Empty;
        }

        foreach (var candidateExe in SelectPrimaryExeCandidatesInDir(installLoc, wingetId, appName, entry.DisplayName, enumExes))
        {
            var v = CleanInstalledVersion(readVer(candidateExe));
            if (!string.IsNullOrEmpty(v) && v != "0.0.0.0")
            {
                return v;
            }
        }

        return string.Empty;
    }

    private static string ExtractIconExePath(string? displayIcon)
    {
        var raw = (displayIcon ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }
        var comma = raw.LastIndexOf(',');
        if (comma > 0)
        {
            raw = raw[..comma].Trim();
        }
        raw = raw.Trim('"').Trim();
        if (!raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }
        var fileName = Path.GetFileName(raw);
        return IsIgnoredHelperExeName(fileName) ? string.Empty : raw;
    }

    private static List<string> SelectPrimaryExeCandidatesInDir(
        string installLocation,
        string wingetId,
        string appName,
        string displayName,
        Func<string, IEnumerable<string>> enumExes)
    {
        List<string> candidates;
        try
        {
            candidates = enumExes(installLocation)
                .Where(p => !string.IsNullOrWhiteSpace(p) &&
                            p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                            !IsIgnoredHelperExeName(Path.GetFileName(p)))
                .ToList();
        }
        catch
        {
            return [];
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddToken(string? s)
        {
            var norm = NormalizeAlphaNum(s);
            if (norm.Length >= 3)
            {
                tokens.Add(norm);
            }
        }

        AddToken(appName);
        AddToken(displayName);
        var idParts = (wingetId ?? string.Empty).Split('.', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in idParts)
        {
            AddToken(part);
        }

        var exactMatches = new List<string>();
        var partialMatches = new List<string>();
        foreach (var exePath in candidates)
        {
            var stem = NormalizeAlphaNum(Path.GetFileNameWithoutExtension(exePath));
            if (string.IsNullOrEmpty(stem))
            {
                continue;
            }
            if (tokens.Contains(stem))
            {
                exactMatches.Add(exePath);
            }
            else if (tokens.Any(t => stem.Contains(t, StringComparison.OrdinalIgnoreCase) || t.Contains(stem, StringComparison.OrdinalIgnoreCase)))
            {
                partialMatches.Add(exePath);
            }
        }

        if (exactMatches.Count > 0 || partialMatches.Count > 0)
        {
            exactMatches.AddRange(partialMatches);
            return exactMatches;
        }

        return candidates.Count == 1 ? [candidates[0]] : [];
    }

    private static bool IsIgnoredHelperExeName(string? fileName)
    {
        var lower = (fileName ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(lower))
        {
            return true;
        }
        return lower.StartsWith("unins", StringComparison.Ordinal) ||
               lower.StartsWith("uninstall", StringComparison.Ordinal) ||
               lower.StartsWith("setup", StringComparison.Ordinal) ||
               lower.StartsWith("update", StringComparison.Ordinal) ||
               lower.StartsWith("crash", StringComparison.Ordinal) ||
               lower.StartsWith("plugin_host", StringComparison.Ordinal) ||
               lower.StartsWith("maint", StringComparison.Ordinal) ||
               lower.StartsWith("elevat", StringComparison.Ordinal) ||
               lower.Contains("uninstaller", StringComparison.Ordinal) ||
               lower.Contains("updater", StringComparison.Ordinal);
    }

    private static string NormalizeAlphaNum(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }
        return sb.ToString();
    }

    private static IEnumerable<string> EnumerateDirectoryExesDefault(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return [];
        }
        return Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly);
    }

    private static string? ReadExeVersionDefault(string exePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            var pv = CleanInstalledVersion(info.ProductVersion);
            if (!string.IsNullOrEmpty(pv) && pv != "0.0.0.0")
            {
                return pv;
            }
            var fv = CleanInstalledVersion(info.FileVersion);
            if (!string.IsNullOrEmpty(fv) && fv != "0.0.0.0")
            {
                return fv;
            }
            if (info.FileMajorPart > 0 || info.FileMinorPart > 0 || info.FileBuildPart > 0)
            {
                return $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}";
            }
        }
        catch
        {
            // Ignore unreadable PE metadata.
        }
        return null;
    }

    public static InstallMatch MatchInstalledEssential(
        EssentialApp item,
        IReadOnlyDictionary<string, WingetTableRow> byId,
        IReadOnlyList<RegistryAppEntry> regApps,
        IReadOnlyList<WingetTableRow> wingetRows)
    {
        var wingetKey = (item.WingetId ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(wingetKey) && byId.TryGetValue(wingetKey, out var row))
        {
            return new InstallMatch(
                Installed: true,
                InstalledVer: CleanInstalledVersion(row.Version),
                AvailableVer: row.Available.Trim(),
                ExactWinget: true,
                MatchedVia: "winget");
        }

        var rule = BuildAliasRule(item);
        var bestVer = string.Empty;
        var foundReg = false;
        foreach (var entry in regApps)
        {
            if (MatchesCandidateName(entry.DisplayName, entry.Publisher, item.Name, rule))
            {
                if (!foundReg || (string.IsNullOrEmpty(bestVer) && !string.IsNullOrEmpty(entry.DisplayVersion)))
                {
                    bestVer = entry.DisplayVersion;
                }
                foundReg = true;
            }
        }

        if (foundReg)
        {
            if (string.IsNullOrEmpty(bestVer))
            {
                foreach (var wRow in wingetRows)
                {
                    if (MatchesCandidateName(wRow.Name, string.Empty, item.Name, rule))
                    {
                        var v = CleanInstalledVersion(wRow.Version);
                        if (!string.IsNullOrEmpty(v))
                        {
                            bestVer = v;
                            break;
                        }
                    }
                }
            }
            return new InstallMatch(true, bestVer, string.Empty, false, "registry");
        }

        foreach (var wRow in wingetRows)
        {
            if (MatchesCandidateName(wRow.Name, string.Empty, item.Name, rule))
            {
                return new InstallMatch(
                    Installed: true,
                    InstalledVer: CleanInstalledVersion(wRow.Version),
                    AvailableVer: wRow.Available.Trim(),
                    ExactWinget: false,
                    MatchedVia: "winget_name");
            }
        }

        return new InstallMatch(false, string.Empty, string.Empty, false, string.Empty);
    }

    public static string DescribeDetectionSource(string via) => via switch
    {
        "registry" => "Windows Registry",
        "winget_name" => "Winget / MSIX",
        _ => "Winget",
    };

    public static List<WingetTableRow> AnnotateSearchRowsInstalled(
        IReadOnlyList<WingetTableRow> rows,
        IReadOnlyDictionary<string, WingetTableRow> byId,
        IReadOnlyList<RegistryAppEntry> regApps,
        IReadOnlyList<WingetTableRow> wingetRows,
        IReadOnlyDictionary<string, IgnoredApp> ignoredMap)
    {
        var output = new List<WingetTableRow>(rows.Count);
        foreach (var srcRow in rows)
        {
            var r = new WingetTableRow
            {
                Name = srcRow.Name,
                Id = srcRow.Id,
                Version = CleanInstalledVersion(srcRow.Version),
                Available = srcRow.Available,
                Match = srcRow.Match,
                Source = srcRow.Source,
                IconUrl = !string.IsNullOrEmpty(srcRow.IconUrl)
                    ? srcRow.IconUrl
                    : IconDatabaseService.Default.Lookup("winget", srcRow.Id, srcRow.Name).Icon,
            };

            var probe = new EssentialApp
            {
                Id = r.Id,
                Name = r.Name,
                WingetId = r.Id,
                Source = r.Source,
            };
            var match = MatchInstalledEssential(probe, byId, regApps, wingetRows);
            if (match.Installed)
            {
                r.Installed = true;
                r.InstalledVer = match.InstalledVer;
                r.MatchedBy = DescribeDetectionSource(match.MatchedVia);

                ignoredMap.TryGetValue(r.Id.Trim(), out var ignEntry);
                var candidateAvail = match.AvailableVer.Trim();
                if (string.IsNullOrEmpty(candidateAvail) &&
                    !match.ExactWinget &&
                    !string.IsNullOrEmpty(match.InstalledVer) &&
                    !string.IsNullOrEmpty(r.Version) &&
                    PathManagerService.CompareSemver(match.InstalledVer, r.Version) < 0)
                {
                    candidateAvail = r.Version.Trim();
                }

                var (fullIgn, verSkipped) = IgnoredConfigService.EvaluatePolicy(ignEntry, ignEntry is not null, candidateAvail);
                if (!fullIgn && !verSkipped && !string.IsNullOrEmpty(candidateAvail))
                {
                    r.Available = candidateAvail;
                    r.HasUpdate = true;
                }
            }
            output.Add(r);
        }
        return output;
    }

    private static AliasRule BuildAliasRule(EssentialApp item)
    {
        if (!string.IsNullOrWhiteSpace(item.WingetId) && AliasRulesByKey.TryGetValue(item.WingetId.Trim(), out var byWinget))
        {
            return byWinget;
        }
        if (!string.IsNullOrWhiteSpace(item.Id) && AliasRulesByKey.TryGetValue(item.Id.Trim(), out var byId))
        {
            return byId;
        }
        return new AliasRule([(item.Name ?? string.Empty).Trim().ToLowerInvariant()]);
    }

    private static bool MatchesCandidateName(string candName, string candPublisher, string targetName, AliasRule rule)
    {
        var cLower = (candName ?? string.Empty).Trim().ToLowerInvariant();
        var tLower = (targetName ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(cLower))
        {
            return false;
        }
        if (HasConflictingChannel(cLower, tLower))
        {
            return false;
        }
        if (tLower.Contains("x64", StringComparison.Ordinal) && cLower.Contains("(x86)", StringComparison.Ordinal))
        {
            return false;
        }
        if (!string.IsNullOrEmpty(rule.Publisher) && !string.IsNullOrEmpty(candPublisher))
        {
            if (!candPublisher.Contains(rule.Publisher, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        foreach (var pref in rule.Prefixes)
        {
            if (string.IsNullOrEmpty(pref))
            {
                continue;
            }
            if (cLower == pref)
            {
                return true;
            }
            if (cLower.StartsWith(pref + " ", StringComparison.Ordinal) ||
                cLower.StartsWith(pref + "-", StringComparison.Ordinal) ||
                cLower.StartsWith(pref + "(", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasConflictingChannel(string candLower, string targetLower)
    {
        foreach (var marker in ChannelMarkers)
        {
            if (candLower.Contains(marker, StringComparison.Ordinal) &&
                !targetLower.Contains(marker, StringComparison.Ordinal))
            {
                return true;
            }
        }

        foreach (var token in candLower.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "dev" && !targetLower.Contains("dev", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static string CleanTerminalFrames(string raw)
    {
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        var outLines = new List<string>(lines.Length);
        foreach (var line in lines)
        {
            var crIdx = line.LastIndexOf('\r');
            var trimmed = (crIdx >= 0 ? line[(crIdx + 1)..] : line).Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                outLines.Add(trimmed);
            }
        }
        return string.Join("\n", outLines);
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunUtf8CaptureAsync(
        string exe,
        IReadOnlyList<string> args,
        CancellationToken ct)
    {
        var si = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args)
        {
            si.ArgumentList.Add(a);
        }

        using var proc = new Process { StartInfo = si };
        if (!proc.Start())
        {
            return (-1, string.Empty, "Failed to start process");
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

        return (proc.ExitCode, await t1.ConfigureAwait(false), await t2.ConfigureAwait(false));
    }
}
