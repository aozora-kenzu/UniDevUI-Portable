namespace UniDevUI.Core.Models;

public sealed record ManagerEnv(
    string Id,
    string Name,
    bool Available,
    string Version,
    string ExePath);

public sealed class PackageEntry
{
    public string Manager { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string AvailableVer { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Homepage { get; set; } = string.Empty;
    public string IconUrl { get; set; } = string.Empty;
    public bool Installed { get; set; }
    public string InstalledVer { get; set; } = string.Empty;
    public bool HasUpdate { get; set; }
}

public sealed record IconMedia(string Icon, List<string> Screenshots);

public sealed record UpdateTarget(
    string Manager,
    string Name,
    string PackageId,
    string Source,
    string AvailableVer);
