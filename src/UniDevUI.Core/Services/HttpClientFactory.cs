namespace UniDevUI.Core.Services;

/// <summary>
/// Creates long-lived HttpClient instances backed by SocketsHttpHandler with
/// PooledConnectionLifetime so DNS changes are respected while the app stays resident in tray.
/// </summary>
public static class HttpClientFactory
{
    public static HttpClient Create(TimeSpan timeout, string userAgent, bool allowAutoRedirect = true, string? acceptHeader = null)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AllowAutoRedirect = allowAutoRedirect,
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = timeout,
        };

        if (!string.IsNullOrWhiteSpace(userAgent))
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        }

        if (!string.IsNullOrWhiteSpace(acceptHeader))
        {
            client.DefaultRequestHeaders.Accept.ParseAdd(acceptHeader);
        }

        return client;
    }
}
