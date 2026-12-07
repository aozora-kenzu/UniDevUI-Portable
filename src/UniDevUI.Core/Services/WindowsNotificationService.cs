using System.Diagnostics;
using System.Security;
using System.Text;

namespace UniDevUI.Core.Services;

public static class WindowsNotificationService
{
    public static string EscapeXml(string? text) =>
        SecurityElement.Escape(text ?? string.Empty) ?? string.Empty;

    public static string BuildToastPowerShellScript(string title, string message)
    {
        var safeTitle = EscapeXml(title);
        var safeBody = EscapeXml(message);
        var xml = $"<toast><visual><binding template=\"ToastGeneric\"><text>{safeTitle}</text><text>{safeBody}</text></binding></visual></toast>";
        var xmlBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(xml));

        return $$"""
            $xmlText = [System.Text.Encoding]::UTF8.GetString([System.Convert]::FromBase64String('{{xmlBase64}}'))
            try {
                [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
                [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null
                $doc = New-Object Windows.Data.Xml.Dom.XmlDocument
                $doc.LoadXml($xmlText)
                $toast = [Windows.UI.Notifications.ToastNotification]::new($doc)
                $aumid = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
                [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($aumid).Show($toast)
            } catch { }
            """;
    }

    public static void ShowDesktopNotification(string title, string message)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var script = BuildToastPowerShellScript(title, message);
                var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoLogo -NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                });
                proc?.WaitForExit(4500);
            }
            catch
            {
                // Desktop toast is best-effort only.
            }
        });
    }
}
