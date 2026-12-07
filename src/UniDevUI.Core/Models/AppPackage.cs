namespace UniDevUI.Core.Models;

public sealed record VersionEntry(string Version, string Url)
{
    public override string ToString() => $"v{Version}";
}

public sealed class AppPackage
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "core"; // "core" | "stack"
    public string BinSubdir { get; set; } = string.Empty;
    public string Binary { get; set; } = string.Empty;
    public string LtsProvider { get; set; } = "manual";
    public string Description { get; set; } = string.Empty;
    public List<VersionEntry> Versions { get; set; } = [];

    public string LatestConfiguredVersion => Versions.Count > 0 ? Versions[0].Version : string.Empty;
    public string CategoryLabel => Category == "stack" ? "Dev Stack" : "Core";
    public bool HasBinSubdir => !string.IsNullOrWhiteSpace(BinSubdir);
}
