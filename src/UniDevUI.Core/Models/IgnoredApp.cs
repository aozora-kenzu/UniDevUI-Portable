namespace UniDevUI.Core.Models;

public sealed class IgnoredApp
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public bool WingetPinned { get; set; }
    public string SkippedVersion { get; set; } = string.Empty;
    public string PauseUntil { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}
