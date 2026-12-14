using System.Diagnostics;
using System.Text;

namespace UniDevUI.Core.Services;

/// <summary>
/// Provides crash-safe atomic file writes and corrupt configuration backup helpers.
/// </summary>
public static class AtomicFileService
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>
    /// Atomically writes text content via a unique staging temp file and File.Replace / File.Move.
    /// </summary>
    public static void WriteAllTextAtomic(
        string path,
        string content,
        Encoding? encoding = null,
        Action<string, string, string>? replaceAction = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Target path cannot be empty.", nameof(path));
        }

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = $"{path}.tmp.{Guid.NewGuid():N}";
        try
        {
            File.WriteAllText(tmpPath, content, encoding ?? Utf8NoBom);
            if (File.Exists(path))
            {
                var backupPath = $"{path}.bak";
                try
                {
                    if (replaceAction is not null)
                    {
                        replaceAction(tmpPath, path, backupPath);
                    }
                    else
                    {
                        File.Replace(tmpPath, path, backupPath, ignoreMetadataErrors: true);
                    }
                }
                catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
                {
                    File.Move(tmpPath, path, overwrite: true);
                }
            }
            else
            {
                File.Move(tmpPath, path, overwrite: true);
            }
        }
        catch
        {
            try
            {
                if (File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch
            {
                // Best-effort temp cleanup on write failure.
            }
            throw;
        }
    }

    /// <summary>
    /// Preserves a corrupt file beside the original before resetting to defaults.
    /// </summary>
    public static string? PreserveCorruptFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
            var corruptPath = $"{path}.corrupt-{stamp}";
            if (File.Exists(corruptPath))
            {
                corruptPath = $"{corruptPath}-{Guid.NewGuid().ToString("N")[..6]}";
            }

            File.Copy(path, corruptPath, overwrite: false);
            Trace.TraceWarning($"Preserved corrupt file '{path}' to '{corruptPath}'.");
            return corruptPath;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Failed preserving corrupt file '{path}': {ex.Message}");
            return null;
        }
    }
}
