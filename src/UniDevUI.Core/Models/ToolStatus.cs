namespace UniDevUI.Core.Models;

public sealed class ToolVariantStatus
{
    public string Key { get; set; } = string.Empty; // e.g. "2026", "2022"
    public string Label { get; set; } = string.Empty;
    public bool Installed { get; set; }
    public string Version { get; set; } = string.Empty;
    public string RawVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string VersionStatus { get; set; } = "not_installed";
    public string Location { get; set; } = string.Empty;
    public string CommandHint { get; set; } = string.Empty;
    public long DownloadSize { get; set; }

    public string DisplayLabel => Installed ? $"{Label} ✓" : Label;

    public override string ToString() => DisplayLabel;
}

public sealed class ToolStatus
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "cli"; // "cli" | "sdk" | "pkgmgr"
    public bool Installed { get; set; }
    public string Version { get; set; } = string.Empty;
    public string RawVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string VersionStatus { get; set; } = "not_installed"; // "uptodate" | "outdated" | "ahead" | "not_installed" | "unknown"
    public string Location { get; set; } = string.Empty;
    public string BinDir { get; set; } = string.Empty;
    public bool InPath { get; set; }
    public string Description { get; set; } = string.Empty;
    public string CommandHint { get; set; } = string.Empty;
    public string Requires { get; set; } = string.Empty;
    public long DownloadSize { get; set; }
    public List<ToolVariantStatus> Variants { get; set; } = [];
    public string DefaultVariant { get; set; } = string.Empty;
}
