namespace UniDevUI.Core.Models;

public sealed class EssentialApp
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "utilities"; // browsers | utilities | editors | office | chat | downloaders
    public string WingetId { get; set; } = string.Empty;
    public string Source { get; set; } = "winget"; // winget | msstore
    public bool RequiresUac { get; set; }
    public List<string> Versions { get; set; } = [];
    public string Description { get; set; } = string.Empty;

    public bool IsMsStore => string.Equals(Source, "msstore", StringComparison.OrdinalIgnoreCase);
    public string VersionsLabel => Versions.Count > 0 ? string.Join(", ", Versions) : string.Empty;
    public bool HasMultipleVersions => Versions.Count > 0;
}
