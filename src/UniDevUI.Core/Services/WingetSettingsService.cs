using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UniDevUI.Core.Services;

public sealed record WingetSettingsStatus(
    bool Exists,
    string SettingsPath,
    string Downloader,
    int DoProgressTimeoutSeconds,
    bool IsAccelerated);

public static class WingetSettingsService
{
    private static readonly JsonDocumentOptions ReadDocOpts = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteOpts = new()
    {
        WriteIndented = true,
    };

    public static string DefaultSettingsPath()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            local = Path.Combine(home, "AppData", "Local");
        }
        return Path.Combine(local, "Packages", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", "LocalState", "settings.json");
    }

    public static WingetSettingsStatus InspectStatus(string? customPath = null)
    {
        var path = string.IsNullOrWhiteSpace(customPath) ? DefaultSettingsPath() : customPath;
        if (!File.Exists(path))
        {
            return new WingetSettingsStatus(false, path, "default", 0, false);
        }

        try
        {
            var raw = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return new WingetSettingsStatus(true, path, "default", 0, false);
            }

            var root = JsonNode.Parse(raw, documentOptions: ReadDocOpts)?.AsObject();
            var net = root?["network"] as JsonObject;
            var downloader = net?["downloader"]?.GetValue<string>()?.Trim() ?? "default";
            var timeout = 0;
            if (net?["doProgressTimeoutInSeconds"] is JsonValue tv && tv.TryGetValue<int>(out var parsedTimeout))
            {
                timeout = parsedTimeout;
            }

            var accelerated = string.Equals(downloader, "wininet", StringComparison.OrdinalIgnoreCase);
            return new WingetSettingsStatus(true, path, downloader, timeout, accelerated);
        }
        catch
        {
            return new WingetSettingsStatus(true, path, "unknown", 0, false);
        }
    }

    public static WingetSettingsStatus SetDownloadAccelerator(bool enable, string? customPath = null)
    {
        var path = string.IsNullOrWhiteSpace(customPath) ? DefaultSettingsPath() : customPath;
        JsonObject root;

        if (File.Exists(path))
        {
            try
            {
                var raw = File.ReadAllText(path);
                root = (!string.IsNullOrWhiteSpace(raw)
                    ? JsonNode.Parse(raw, documentOptions: ReadDocOpts) as JsonObject
                    : null) ?? [];
            }
            catch
            {
                root = [];
            }
        }
        else
        {
            root = new JsonObject
            {
                ["$schema"] = "https://aka.ms/winget-settings.schema.json",
            };
        }

        if (!root.ContainsKey("$schema"))
        {
            root["$schema"] = "https://aka.ms/winget-settings.schema.json";
        }

        var network = root["network"] as JsonObject ?? [];
        if (enable)
        {
            network["downloader"] = "wininet";
            if (network["doProgressTimeoutInSeconds"] is null)
            {
                network["doProgressTimeoutInSeconds"] = 60;
            }
        }
        else
        {
            network["downloader"] = "default";
        }
        root["network"] = network;

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = root.ToJsonString(WriteOpts) + Environment.NewLine;
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);

        return InspectStatus(path);
    }
}
