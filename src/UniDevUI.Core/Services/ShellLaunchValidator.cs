namespace UniDevUI.Core.Services;

/// <summary>
/// Validates external URLs and local filesystem paths before passing them to ShellExecute.
/// </summary>
public static class ShellLaunchValidator
{
    public static bool TryValidateHttpUrl(string? raw, out Uri? validUri)
    {
        validUri = null;
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        validUri = uri;
        return true;
    }

    public static bool TryValidateExistingPath(string? raw, out string fullPath)
    {
        fullPath = string.Empty;
        var trimmed = (raw ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        // Reject URI schemes such as file:, ms-msdt:, ms-settings:, etc.
        if (trimmed.Contains("://", StringComparison.Ordinal) ||
            trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var colonIdx = trimmed.IndexOf(':');
        if (colonIdx >= 0 && colonIdx != 1)
        {
            return false;
        }
        if (colonIdx == 1 && !char.IsAsciiLetter(trimmed[0]))
        {
            return false;
        }

        try
        {
            var candidate = Path.GetFullPath(trimmed);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return false;
            }
            fullPath = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
