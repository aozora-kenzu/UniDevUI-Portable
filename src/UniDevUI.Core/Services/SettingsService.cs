using System.Text.Json;
using UniDevUI.Core.Models;

namespace UniDevUI.Core.Services;

public static class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppSettings DefaultSettings() => new()
    {
        BaseDir = AppSettings.DefaultBaseDir,
        Language = "en",
        CloseAction = "ask",
        AutoStart = false,
        StartInTray = true,
        AutoCheckUpdates = true,
        AutoCheckIntervalHours = 6,
        DelayStartupScan = true,
        LastCheckUnix = 0,
        WindowMaximized = false,
        WindowWidth = 0,
        WindowHeight = 0,
        CargoBuildJobs = 0,
        CargoPreferBinstall = true,
        CargoLowPriority = true
    };

    public static AppSettings Normalize(AppSettings s)
    {
        var baseDir = AppSettings.DefaultBaseDir;
        if (!string.IsNullOrWhiteSpace(s.BaseDir))
        {
            try
            {
                baseDir = Path.GetFullPath(s.BaseDir.Trim());
            }
            catch
            {
                baseDir = AppSettings.DefaultBaseDir;
            }
        }

        var lang = string.Equals(s.Language?.Trim(), "id", StringComparison.OrdinalIgnoreCase)
            ? "id"
            : "en";

        var closeAction = (s.CloseAction ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "tray" => "tray",
            "quit" => "quit",
            _ => "ask"
        };

        var interval = s.AutoCheckIntervalHours switch
        {
            1 or 3 or 6 or 12 or 24 => s.AutoCheckIntervalHours,
            <= 0 => 6,
            > 24 => 24,
            _ => s.AutoCheckIntervalHours
        };

        var intervalMinutes = s.AutoCheckIntervalMinutes == 0
            ? 0
            : (s.AutoCheckIntervalMinutes < 0 ? interval * 60 : Math.Clamp(s.AutoCheckIntervalMinutes, 15, 1440));

        var winW = s.WindowWidth > 0 ? Math.Clamp(s.WindowWidth, 1000, 7680) : 0;
        var winH = s.WindowHeight > 0 ? Math.Clamp(s.WindowHeight, 620, 4320) : 0;
        var cargoJobs = s.CargoBuildJobs <= 0 ? 0 : Math.Clamp(s.CargoBuildJobs, 1, 64);

        return new AppSettings
        {
            BaseDir = baseDir,
            Language = lang,
            CloseAction = closeAction,
            AutoStart = s.AutoStart,
            StartInTray = s.StartInTray,
            AutoCheckUpdates = s.AutoCheckUpdates,
            AutoCheckIntervalHours = s.AutoCheckIntervalMinutes == 0 ? 0 : interval,
            AutoCheckIntervalMinutes = intervalMinutes,
            DelayStartupScan = s.DelayStartupScan,
            LastCheckUnix = s.LastCheckUnix,
            WindowMaximized = s.WindowMaximized,
            WindowWidth = winW,
            WindowHeight = winH,
            CargoBuildJobs = cargoJobs,
            CargoPreferBinstall = s.CargoPreferBinstall,
            CargoLowPriority = s.CargoLowPriority
        };
    }

    public static string SettingsPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            appData = Path.Combine(home, "AppData", "Roaming");
        }
        return Path.Combine(appData, "UniDevUI", "settings.json");
    }

    public static AppSettings Load(string? customPath = null)
    {
        var path = string.IsNullOrWhiteSpace(customPath) ? SettingsPath() : customPath;
        try
        {
            if (!File.Exists(path))
            {
                return DefaultSettings();
            }

            var raw = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<AppSettings>(raw, JsonOptions);
            return parsed is null ? DefaultSettings() : Normalize(parsed);
        }
        catch
        {
            AtomicFileService.PreserveCorruptFile(path);
            return DefaultSettings();
        }
    }

    public static void Save(AppSettings settings, string? customPath = null)
    {
        var path = string.IsNullOrWhiteSpace(customPath) ? SettingsPath() : customPath;
        var normalized = Normalize(settings);
        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        AtomicFileService.WriteAllTextAtomic(path, json);
    }
}
