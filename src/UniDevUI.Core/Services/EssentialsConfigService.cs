using System.Text;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static class EssentialsConfigService
{
    public static string ConfigPath(string appDir) => Path.Combine(appDir, "data", "essentials.conf");

    public static string EnsureConfig(string appDir)
    {
        var confPath = ConfigPath(appDir);
        Directory.CreateDirectory(Path.GetDirectoryName(confPath)!);

        if (!File.Exists(confPath))
        {
            var legacyPath = Path.Combine(appDir, "essentials.conf");
            if (File.Exists(legacyPath))
            {
                File.Move(legacyPath, confPath);
            }
            else
            {
                File.WriteAllText(confPath, DefaultEssentialsConf(), new UTF8Encoding(false));
            }
        }
        return confPath;
    }

    public static (List<EssentialApp> Apps, List<string> Warnings) ParseFile(string confPath)
    {
        var content = File.ReadAllText(confPath);
        return ParseString(content);
    }

    public static (List<EssentialApp> Apps, List<string> Warnings) ParseString(string content)
    {
        var apps = new List<EssentialApp>();
        var warnings = new List<string>();
        EssentialApp? current = null;

        void Flush()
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
                current.Category = "utilities";
            }
            if (string.IsNullOrWhiteSpace(current.Source))
            {
                current.Source = "winget";
            }
            if (!string.IsNullOrWhiteSpace(current.WingetId))
            {
                apps.Add(current);
            }
            else
            {
                warnings.Add($"essentials [{current.Id}]: missing winget_id, skipped");
            }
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
                Flush();
                var id = line[1..^1].Trim();
                if (string.IsNullOrEmpty(id))
                {
                    warnings.Add($"essentials line {lineNum}: empty section ID");
                    continue;
                }
                current = new EssentialApp { Id = id, Category = "utilities", Source = "winget" };
                continue;
            }

            if (current is null)
            {
                continue;
            }

            var eqIdx = line.IndexOf('=');
            if (eqIdx <= 0)
            {
                warnings.Add($"essentials line {lineNum}: invalid key=value format");
                continue;
            }

            var key = line[..eqIdx].Trim().ToLowerInvariant();
            var val = line[(eqIdx + 1)..].Trim();

            switch (key)
            {
                case "name":
                    current.Name = val;
                    break;
                case "category":
                    current.Category = val.ToLowerInvariant();
                    break;
                case "winget_id":
                    current.WingetId = val;
                    break;
                case "source":
                    current.Source = val.ToLowerInvariant();
                    break;
                case "requires_uac":
                    current.RequiresUac = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase)
                                       || val == "1"
                                       || string.Equals(val, "yes", StringComparison.OrdinalIgnoreCase);
                    break;
                case "versions":
                    foreach (var part in val.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (!string.IsNullOrEmpty(part))
                        {
                            current.Versions.Add(part);
                        }
                    }
                    break;
                case "description":
                    current.Description = val;
                    break;
            }
        }

        Flush();
        return (apps, warnings);
    }

    public static List<string> SyncMissingDefaults(string confPath)
    {
        var (existing, _) = ParseFile(confPath);
        var seenId = new HashSet<string>(existing.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
        var seenWinget = new HashSet<string>(existing.Select(a => a.WingetId), StringComparer.OrdinalIgnoreCase);

        var (defaults, _) = ParseString(DefaultEssentialsConf());
        var added = new List<string>();
        var buf = new StringBuilder();

        foreach (var d in defaults)
        {
            if (seenId.Contains(d.Id) || seenWinget.Contains(d.WingetId))
            {
                continue;
            }
            added.Add(d.Id);
            buf.Append("\r\n\r\n");
            buf.Append(FormatEssentialBlock(d));
        }

        if (added.Count == 0)
        {
            return added;
        }

        var raw = File.ReadAllText(confPath).TrimEnd('\r', '\n');
        File.WriteAllText(confPath, raw + buf + "\r\n", new UTF8Encoding(false));
        return added;
    }

    public static string FormatEssentialBlock(EssentialApp a)
    {
        var lines = new List<string>
        {
            $"[{a.Id}]",
            $"name = {a.Name}",
            $"category = {a.Category}",
            $"winget_id = {a.WingetId}",
            $"source = {a.Source}",
            $"requires_uac = {(a.RequiresUac ? "true" : "false")}"
        };
        if (a.Versions.Count > 0)
        {
            lines.Add($"versions = {string.Join(", ", a.Versions)}");
        }
        if (!string.IsNullOrEmpty(a.Description))
        {
            lines.Add($"description = {a.Description}");
        }
        return string.Join("\r\n", lines);
    }

    public static bool AppendCustomApp(string confPath, EssentialApp app)
    {
        var (existing, _) = ParseFile(confPath);
        var wingetKey = (app.WingetId ?? string.Empty).Trim();
        var idKey = (app.Id ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(wingetKey))
        {
            throw new ArgumentException("WingetId cannot be empty.", nameof(app));
        }

        if (existing.Any(x =>
                string.Equals(x.WingetId, wingetKey, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(idKey) && string.Equals(x.Id, idKey, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        var safeId = !string.IsNullOrWhiteSpace(idKey) ? idKey : SanitizeSectionId(wingetKey);
        if (string.IsNullOrWhiteSpace(safeId))
        {
            safeId = SanitizeSectionId(app.Name);
        }
        if (string.IsNullOrWhiteSpace(safeId))
        {
            safeId = "custom_app";
        }

        var usedIds = new HashSet<string>(existing.Select(x => x.Id), StringComparer.OrdinalIgnoreCase);
        var uniqueId = safeId;
        var suffix = 2;
        while (usedIds.Contains(uniqueId))
        {
            uniqueId = $"{safeId}_{suffix++}";
        }

        var normalized = new EssentialApp
        {
            Id = uniqueId,
            Name = string.IsNullOrWhiteSpace(app.Name) ? wingetKey : app.Name.Trim(),
            Category = string.IsNullOrWhiteSpace(app.Category) ? "utilities" : app.Category.Trim().ToLowerInvariant(),
            WingetId = wingetKey,
            Source = string.IsNullOrWhiteSpace(app.Source) ? "winget" : app.Source.Trim().ToLowerInvariant(),
            RequiresUac = app.RequiresUac,
            Versions = app.Versions,
            Description = app.Description?.Trim() ?? string.Empty,
        };

        var raw = File.Exists(confPath) ? File.ReadAllText(confPath).TrimEnd('\r', '\n') : DefaultEssentialsConf().TrimEnd('\r', '\n');
        var combined = raw + "\r\n\r\n" + FormatEssentialBlock(normalized) + "\r\n";
        File.WriteAllText(confPath, combined, new UTF8Encoding(false));
        return true;
    }

    private static string SanitizeSectionId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '_')
            {
                sb.Append('_');
            }
        }
        return sb.ToString().Trim('_');
    }

    public static string DefaultEssentialsConf() => """
        # ==============================================================================
        # UniDevUI - Windows Apps Essentials (Winget)
        # ==============================================================================
        # File ini tersimpan di folder tempat UniDevUI.exe berada.
        # Edit dengan Notepad, simpan, lalu klik "Reload" di UniDevUI.
        #
        # Category yang tersedia: browsers | utilities | editors | office | chat | downloaders
        # ==============================================================================

        # --- Browsers ---

        [firefox]
        name = Mozilla Firefox
        category = browsers
        winget_id = Mozilla.Firefox
        source = winget
        requires_uac = false
        description = Open-source privacy-focused web browser

        [chrome]
        name = Google Chrome
        category = browsers
        winget_id = Google.Chrome
        source = winget
        requires_uac = true
        description = Fast web browser by Google

        [brave]
        name = Brave Browser
        category = browsers
        winget_id = Brave.Brave
        source = winget
        requires_uac = false
        description = Chromium browser with built-in ad & tracker blocker

        # --- Archives & Utilities ---

        [nanazip]
        name = NanaZip
        category = utilities
        winget_id = M2Team.NanaZip
        source = winget
        requires_uac = false
        description = Modern 7-Zip fork with native Windows 11 context menu

        [winrar]
        name = WinRAR
        category = utilities
        winget_id = RARLab.WinRAR
        source = winget
        requires_uac = true
        description = Classic RAR & ZIP archive utility

        [revo]
        name = Revo Uninstaller
        category = utilities
        winget_id = RevoUninstaller.RevoUninstaller
        source = winget
        requires_uac = true
        description = Deep Windows program uninstaller & leftover cleaner

        [lightshot]
        name = Lightshot
        category = utilities
        winget_id = Skillbrains.Lightshot
        source = winget
        requires_uac = true
        description = Lightweight quick screenshot capture & annotation tool

        [stirlingpdf]
        name = Stirling-PDF
        category = utilities
        winget_id = StirlingTools.StirlingPDF
        source = winget
        requires_uac = false
        description = Local self-hosted PDF merge, split, convert & edit suite

        # --- Editors, Shells & Dev Environments ---

        [powershell7]
        name = PowerShell 7
        category = editors
        winget_id = Microsoft.PowerShell
        source = winget
        requires_uac = true
        description = Cross-platform modern PowerShell 7 (pwsh)

        [windowsterminal]
        name = Windows Terminal
        category = editors
        winget_id = Microsoft.WindowsTerminal
        source = winget
        requires_uac = false
        description = Modern tabbed terminal for CMD, PowerShell & WSL

        [notepadpp]
        name = Notepad++
        category = editors
        winget_id = Notepad++.Notepad++
        source = winget
        requires_uac = true
        description = Fast lightweight source code & plain-text editor

        [emeditor]
        name = EmEditor
        category = editors
        winget_id = Emurasoft.EmEditor
        source = winget
        requires_uac = true
        description = High-speed text & large CSV/log file editor

        [sublimetext]
        name = Sublime Text 4
        category = editors
        winget_id = SublimeHQ.SublimeText.4
        source = winget
        requires_uac = true
        description = Ultra-fast code editor

        [vscode]
        name = Visual Studio Code
        category = editors
        winget_id = Microsoft.VisualStudioCode
        source = winget
        requires_uac = false
        description = Extensible IDE & code editor by Microsoft

        [antigravity]
        name = Antigravity
        category = editors
        winget_id = Google.Antigravity
        source = winget
        requires_uac = false
        description = Agentic AI IDE by Google

        [laragon]
        name = Laragon
        category = editors
        winget_id = LeNgocKhoa.Laragon
        source = winget
        requires_uac = true
        versions = latest, 6.0.0
        description = Portable universal dev environment (v6.0.0 has no license popup)

        # --- Media, Office & System Runtimes ---

        [vlc]
        name = VLC Media Player
        category = office
        winget_id = VideoLAN.VLC
        source = winget
        requires_uac = true
        description = Universal open-source audio & video player

        [vcredist]
        name = Visual C++ Redistributable 2015-2022 (x64)
        category = office
        winget_id = Microsoft.VCRedist.2015+.x64
        source = winget
        requires_uac = true
        description = Required C++ runtime DLLs for PHP, Apache & desktop apps

        [libreoffice]
        name = LibreOffice
        category = office
        winget_id = TheDocumentFoundation.LibreOffice
        source = winget
        requires_uac = true
        description = Free open-source Office suite (Writer, Calc, Impress)

        # --- Chat, Mail & Cloud ---

        [whatsapp]
        name = WhatsApp
        category = chat
        winget_id = 9NKSQGP7F2NH
        source = msstore
        requires_uac = false
        description = Official WhatsApp Desktop (via Microsoft Store source)

        [telegram]
        name = Telegram Desktop
        category = chat
        winget_id = Telegram.TelegramDesktop
        source = winget
        requires_uac = false
        description = Fast desktop messaging client

        [discord]
        name = Discord
        category = chat
        winget_id = Discord.Discord
        source = winget
        requires_uac = false
        description = Voice, video & community chat client

        [thunderbird]
        name = Mozilla Thunderbird
        category = chat
        winget_id = Mozilla.Thunderbird
        source = winget
        requires_uac = true
        description = Open-source desktop email, calendar & RSS client

        [googledrive]
        name = Google Drive
        category = chat
        winget_id = Google.GoogleDrive
        source = winget
        requires_uac = true
        description = Google Drive desktop sync & virtual drive client

        # --- Download Managers ---

        [idm]
        name = Internet Download Manager (IDM)
        category = downloaders
        winget_id = Tonec.InternetDownloadManager
        source = winget
        requires_uac = true
        description = Accelerated download manager with browser integration

        [xdm]
        name = Xtreme Download Manager (XDM)
        category = downloaders
        winget_id = subhra74.XtremeDownloadManager
        source = winget
        requires_uac = false
        description = Open-source fast download accelerator & video grabber

        [fdm]
        name = Free Download Manager (FDM)
        category = downloaders
        winget_id = SoftDeluxe.FreeDownloadManager
        source = winget
        requires_uac = true
        description = Free modern download & torrent manager
        """.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n";
}
