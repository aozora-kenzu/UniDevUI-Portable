using System.Text.Json.Serialization;

namespace UniDevUI.Core.Models;

/// <summary>
/// Persisted application preferences stored in %APPDATA%\UniDevUI\settings.json (compatible with v1 schema).
/// </summary>
public sealed class AppSettings
{
    public const string DefaultBaseDir = @"C:\AppPath";

    [JsonPropertyName("baseDir")]
    public string BaseDir { get; set; } = DefaultBaseDir;

    [JsonPropertyName("language")]
    public string Language { get; set; } = "en";

    [JsonPropertyName("closeAction")]
    public string CloseAction { get; set; } = "ask";

    [JsonPropertyName("autoStart")]
    public bool AutoStart { get; set; }

    [JsonPropertyName("startInTray")]
    public bool StartInTray { get; set; } = true;

    [JsonPropertyName("autoCheckUpdates")]
    public bool AutoCheckUpdates { get; set; } = true;

    [JsonPropertyName("autoCheckIntervalHours")]
    public int AutoCheckIntervalHours { get; set; } = 6;

    [JsonPropertyName("autoCheckIntervalMinutes")]
    public int AutoCheckIntervalMinutes { get; set; } = 360;

    public int EffectiveAutoCheckMinutes() =>
        AutoCheckIntervalMinutes >= 0
            ? AutoCheckIntervalMinutes
            : (AutoCheckIntervalHours > 0 ? AutoCheckIntervalHours * 60 : 360);

    [JsonPropertyName("delayStartupScan")]
    public bool DelayStartupScan { get; set; } = true;

    [JsonPropertyName("lastCheckUnix")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long LastCheckUnix { get; set; }

    [JsonPropertyName("windowMaximized")]
    public bool WindowMaximized { get; set; }

    [JsonPropertyName("windowWidth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double WindowWidth { get; set; }

    [JsonPropertyName("windowHeight")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double WindowHeight { get; set; }
}
