namespace UniDevUI.Core.Models;

public sealed record WingetEnvStatus(
    bool WingetAvailable,
    string WingetVersion,
    string WingetPath,
    bool IsAdmin);

public sealed class WingetTableRow
{
    public string Name { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Available { get; set; } = string.Empty;
    public string Match { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public bool Installed { get; set; }
    public string InstalledVer { get; set; } = string.Empty;
    public bool HasUpdate { get; set; }
    public string MatchedBy { get; set; } = string.Empty;
    public string IconUrl { get; set; } = string.Empty;
}

public sealed record RegistryAppEntry(
    string DisplayName,
    string DisplayVersion,
    string Publisher,
    string SubKeyName = "",
    string DisplayIcon = "",
    string InstallLocation = "");

public sealed record InstallMatch(
    bool Installed,
    string InstalledVer,
    string AvailableVer,
    bool ExactWinget,
    string MatchedVia);

public sealed class PackageDetails
{
    public string Manager { get; set; } = string.Empty;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string PublisherUrl { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Moniker { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Homepage { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public string LicenseUrl { get; set; } = string.Empty;
    public string ReleaseDate { get; set; } = string.Empty;
    public string ReleaseNotesUrl { get; set; } = string.Empty;
    public string InstallerType { get; set; } = string.Empty;
    public string InstallerUrl { get; set; } = string.Empty;
    public long InstallerSize { get; set; }
    public string InstallerSha256 { get; set; } = string.Empty;
    public long DownloadCount { get; set; }
    public List<string> Tags { get; set; } = [];
    public string IconUrl { get; set; } = string.Empty;
    public bool Loaded { get; set; }
}
