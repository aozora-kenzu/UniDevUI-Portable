using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
using UniDevUI.App.ViewModels;
using UniDevUI.App.Views;
using UniDevUI.Core.Services;

namespace UniDevUI.App;

public sealed class App : Application
{
    private TrayIcon? _trayIcon;
    private NativeMenuItem? _trayShowItem;
    private NativeMenuItem? _trayCheckLtsItem;
    private NativeMenuItem? _trayRefreshItem;
    private NativeMenuItem? _trayQuitItem;
    private int _lastTrayUpdateCount;
    private WindowIcon? _baseTrayIcon;
    private WindowIcon? _badgedTrayIcon;
    private byte[]? _baseTrayPngBytes;
    private MainWindow? _mainWindow;
    private MainWindowViewModel? _vm;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            _vm = new MainWindowViewModel();
            _mainWindow = new MainWindow
            {
                DataContext = _vm
            };
            desktop.MainWindow = _mainWindow;

            _vm.RequestAppRestartExit = () => Dispatcher.UIThread.Post(() => ShutdownApplication(desktop));
            _vm.RequestBeforeRestartRelease = Program.ReleaseSingleInstance;
            _vm.IsWindowHiddenInTray = () => _mainWindow is { IsVisible: false };
            _vm.OnTrayUpdateStatusChanged = (count, summary, notify) =>
                Dispatcher.UIThread.Post(() => UpdateTrayUpdateBadge(count, summary, notify));
            _vm.OnLanguageChanged = () =>
                Dispatcher.UIThread.Post(RefreshTrayLocalization);

            SetupTrayIcon(desktop);

            Program.StartActivationListener(() =>
            {
                Dispatcher.UIThread.Post(RestoreMainWindow);
            });

            desktop.Exit += (_, _) =>
            {
                _vm?.Dispose();
                DisposeTrayIcon();
                Program.ReleaseSingleInstance();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void SetupTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            using var iconStream = AssetLoader.Open(new Uri("avares://UniDevUI/Assets/icon.ico"));
            using (var rawBmp = new Bitmap(iconStream))
            {
                using var pngMs = new MemoryStream();
                rawBmp.Save(pngMs);
                _baseTrayPngBytes = pngMs.ToArray();
            }

            using var baseIconMs = new MemoryStream(_baseTrayPngBytes, writable: false);
            _baseTrayIcon = new WindowIcon(baseIconMs);

            _trayShowItem = new NativeMenuItem(_vm?.L.TrayShowApp ?? "Show UniDevUI");
            _trayShowItem.Click += (_, _) => Dispatcher.UIThread.Post(RestoreMainWindow);

            _trayCheckLtsItem = new NativeMenuItem(_vm?.L.TrayCheckLts ?? "Check LTS Updates");
            _trayCheckLtsItem.Click += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                RestoreMainWindow();
                if (_vm?.CheckLtsUpdatesCommand.CanExecute(null) == true)
                {
                    _vm.CheckLtsUpdatesCommand.Execute(null);
                }
            });

            _trayRefreshItem = new NativeMenuItem(_vm?.L.TrayRefreshCatalog ?? "Refresh Catalog");
            _trayRefreshItem.Click += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (_vm?.RefreshWindowsAppsCommand.CanExecute(null) == true)
                {
                    _vm.RefreshWindowsAppsCommand.Execute(null);
                }
            });

            _trayQuitItem = new NativeMenuItem(_vm?.L.TrayQuitApp ?? "Quit UniDevUI");
            _trayQuitItem.Click += (_, _) => Dispatcher.UIThread.Post(() => ShutdownApplication(desktop));

            var menu = new NativeMenu();
            menu.Items.Add(_trayShowItem);
            menu.Items.Add(_trayCheckLtsItem);
            menu.Items.Add(_trayRefreshItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(_trayQuitItem);

            _trayIcon = new TrayIcon
            {
                Icon = _baseTrayIcon,
                ToolTipText = _vm?.L.FormatTrayUpdatesTooltip(0) ?? "UniDevUI v2",
                IsVisible = true,
                Menu = menu,
            };
            _trayIcon.Clicked += (_, _) => Dispatcher.UIThread.Post(RestoreMainWindow);

            var icons = new TrayIcons { _trayIcon };
            TrayIcon.SetIcons(this, icons);
            RefreshTrayLocalization();
        }
        catch
        {
            // Non-fatal if shell tray is unavailable.
        }
    }

    private void RestoreMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = _vm?.InitialWindowMaximized == true
                ? WindowState.Maximized
                : WindowState.Normal;
        }
        _mainWindow.Activate();
    }

    private void RefreshTrayLocalization()
    {
        if (_vm is null)
        {
            return;
        }

        var l = _vm.L;
        if (_trayShowItem is not null) _trayShowItem.Header = l.TrayShowApp;
        if (_trayCheckLtsItem is not null) _trayCheckLtsItem.Header = l.TrayCheckLts;
        if (_trayRefreshItem is not null) _trayRefreshItem.Header = l.TrayRefreshCatalog;
        if (_trayQuitItem is not null) _trayQuitItem.Header = l.TrayQuitApp;
        if (_trayIcon is not null) _trayIcon.ToolTipText = l.FormatTrayUpdatesTooltip(_lastTrayUpdateCount);
    }

    private WindowIcon? GetOrCreateBadgedTrayIcon()
    {
        if (_badgedTrayIcon is not null)
        {
            return _badgedTrayIcon;
        }
        if (_baseTrayPngBytes is null)
        {
            return _baseTrayIcon;
        }

        // Buat ikon tray ber-badge satu kali saja dan simpan di cache agar tidak realokasi tiap kali jumlah update berubah.
        using var baseSk = SKBitmap.Decode(_baseTrayPngBytes);
        if (baseSk is null)
        {
            return _baseTrayIcon;
        }

        using var surfaceBitmap = new SKBitmap(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(surfaceBitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(baseSk, new SKRect(0, 0, 32, 32));

        // Halo gelap + titik amber di kanan bawah
        using (var halo = new SKPaint { Color = new SKColor(17, 19, 23, 255), IsAntialias = true })
        {
            canvas.DrawCircle(24, 24, 7.5f, halo);
        }
        using (var dot = new SKPaint { Color = new SKColor(245, 158, 11, 255), IsAntialias = true })
        {
            canvas.DrawCircle(24, 24, 5.5f, dot);
        }
        canvas.Flush();

        using var skImg = SKImage.FromBitmap(surfaceBitmap);
        using var encoded = skImg.Encode(SKEncodedImageFormat.Png, 100);
        if (encoded is null)
        {
            return _baseTrayIcon;
        }

        using var badgedMs = new MemoryStream(encoded.ToArray(), writable: false);
        _badgedTrayIcon = new WindowIcon(badgedMs);
        return _badgedTrayIcon;
    }

    private void UpdateTrayUpdateBadge(int totalUpdates, string summary, bool sendDesktopNotification)
    {
        _lastTrayUpdateCount = totalUpdates;
        var tooltipText = _vm?.L.FormatTrayUpdatesTooltip(totalUpdates)
            ?? (totalUpdates > 0 ? $"UniDevUI v2 — {totalUpdates} update(s) available" : "UniDevUI v2");

        if (_trayIcon is not null)
        {
            try
            {
                if (totalUpdates > 0)
                {
                    var badgedIcon = GetOrCreateBadgedTrayIcon();
                    if (badgedIcon is not null)
                    {
                        _trayIcon.Icon = badgedIcon;
                    }
                    _trayIcon.ToolTipText = tooltipText;
                }
                else if (_baseTrayIcon is not null)
                {
                    _trayIcon.Icon = _baseTrayIcon;
                    _trayIcon.ToolTipText = tooltipText;
                }
            }
            catch
            {
                // Ignore icon update error if shell tray is busy.
            }
        }

        if (sendDesktopNotification && totalUpdates > 0 && !string.IsNullOrWhiteSpace(summary))
        {
            var toastTitle = _vm?.L.FormatTrayToastTitle(totalUpdates)
                ?? $"UniDevUI v2 — {totalUpdates} Update(s) Available";
            WindowsNotificationService.ShowDesktopNotification(toastTitle, summary);
        }
    }

    private void ShutdownApplication(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_mainWindow is not null)
        {
            _mainWindow.AllowApplicationExit = true;
            _mainWindow.Close();
        }
        _vm?.Dispose();
        DisposeTrayIcon();
        Program.ReleaseSingleInstance();
        desktop.Shutdown();
    }

    private void DisposeTrayIcon()
    {
        if (_trayIcon is not null)
        {
            try
            {
                _trayIcon.IsVisible = false;
                _trayIcon.Dispose();
            }
            catch { }
            _trayIcon = null;
        }
    }
}
