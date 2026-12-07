using Avalonia;

namespace UniDevUI.App;

internal static class Program
{
    private const string InstanceMutexName = @"Local\UniDevUI_v2_SingleInstance_Mutex";
    private const string ActivateEventName = @"Local\UniDevUI_v2_Activate_Event";

    private static Mutex? _instanceMutex;
    private static EventWaitHandle? _activateEvent;
    private static CancellationTokenSource? _activateListenerCts;

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var waitForRestart = args.Any(a => string.Equals(a, "--elevated-wait", StringComparison.OrdinalIgnoreCase));
        var createdNew = false;
        try
        {
            var attempts = waitForRestart ? 20 : 1;
            for (var i = 0; i < attempts; i++)
            {
                _instanceMutex = new Mutex(initiallyOwned: true, name: InstanceMutexName, out createdNew);
                if (createdNew)
                {
                    break;
                }
                _instanceMutex.Dispose();
                _instanceMutex = null;
                if (i + 1 < attempts)
                {
                    Thread.Sleep(150);
                }
            }

            if (!createdNew)
            {
                // Signal existing instance to bring its window forward, then exit cleanly.
                try
                {
                    if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var existingEvent))
                    {
                        using (existingEvent)
                        {
                            existingEvent.Set();
                        }
                    }
                }
                catch { }
                return;
            }

            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            ReleaseSingleInstance();
        }
    }

    public static void StartActivationListener(Action onActivate)
    {
        if (_activateEvent is null || _activateListenerCts is not null)
        {
            return;
        }

        _activateListenerCts = new CancellationTokenSource();
        var ct = _activateListenerCts.Token;
        var ev = _activateEvent;

        Task.Run(() =>
        {
            WaitHandle[] handles = [ev, ct.WaitHandle];
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var idx = WaitHandle.WaitAny(handles);
                    if (idx == 0 && !ct.IsCancellationRequested)
                    {
                        onActivate();
                    }
                    else
                    {
                        break;
                    }
                }
                catch
                {
                    break;
                }
            }
        }, ct);
    }

    public static void ReleaseSingleInstance()
    {
        try { _activateListenerCts?.Cancel(); } catch { }
        try { _activateListenerCts?.Dispose(); } catch { }
        _activateListenerCts = null;

        try { _activateEvent?.Dispose(); } catch { }
        _activateEvent = null;

        if (_instanceMutex is not null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            try { _instanceMutex.Dispose(); } catch { }
            _instanceMutex = null;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
