namespace UniDevUI.Core.Models;

public sealed record TerminalLogEntry(
    string Timestamp,
    string Level,
    string MessageEn,
    string MessageId)
{
    public string FormatMessage(string language) =>
        string.Equals(language, "id", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(MessageId)
            ? MessageId
            : MessageEn;
}
