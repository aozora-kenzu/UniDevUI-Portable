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
    private WindowIcon? _baseTrayIcon;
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

            SetupTrayIcon(desktop);

            Program.StartActivationListener(() =>
            {
                Dispatcher.UIThread.Post(RestoreMainWindow);
            });

            desktop.Exit += (_, _) =>
            {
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

            var showItem = new NativeMenuItem("Show UniDevUI");
            showItem.Click += (_, _) => Dispatcher.UIThread.Post(RestoreMainWindow);

            var checkLtsItem = new NativeMenuItem("Check LTS Updates");
            checkLtsItem.Click += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                RestoreMainWindow();
                if (_vm?.CheckLtsUpdatesCommand.CanExecute(null) == true)
                {
                    _vm.CheckLtsUpdatesCommand.Execute(null);
                }
            });

            var refreshItem = new NativeMenuItem("Refresh Catalog");
            refreshItem.Click += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (_vm?.RefreshWindowsAppsCommand.CanExecute(null) == true)
                {
                    _vm.RefreshWindowsAppsCommand.Execute(null);
                }
            });

            var quitItem = new NativeMenuItem("Quit UniDevUI");
            quitItem.Click += (_, _) => Dispatcher.UIThread.Post(() => ShutdownApplication(desktop));

            var menu = new NativeMenu();
            menu.Items.Add(showItem);
            menu.Items.Add(checkLtsItem);
            menu.Items.Add(refreshItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(quitItem);

            _trayIcon = new TrayIcon
            {
                Icon = _baseTrayIcon,
                ToolTipText = "UniDevUI v2",
                IsVisible = true,
                Menu = menu,
            };
            _trayIcon.Clicked += (_, _) => Dispatcher.UIThread.Post(RestoreMainWindow);

            var icons = new TrayIcons { _trayIcon };
            TrayIcon.SetIcons(this, icons);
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

    private void UpdateTrayUpdateBadge(int totalUpdates, string summary, bool sendDesktopNotification)
    {
        if (_trayIcon is not null)
        {
            try
            {
                if (totalUpdates > 0 && _baseTrayPngBytes is not null)
                {
                    using var baseSk = SKBitmap.Decode(_baseTrayPngBytes);
                    if (baseSk is not null)
                    {
                        using var surfaceBitmap = new SKBitmap(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
                        using var canvas = new SKCanvas(surfaceBitmap);
                        canvas.Clear(SKColors.Transparent);
                        canvas.DrawBitmap(baseSk, new SKRect(0, 0, 32, 32));

                        // Crisp dark halo + amber notification badge at bottom-right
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
                        if (encoded is not null)
                        {
                            using var badgedMs = new MemoryStream(encoded.ToArray(), writable: false);
                            _trayIcon.Icon = new WindowIcon(badgedMs);
                        }
                    }
                    _trayIcon.ToolTipText = $"UniDevUI v2 — {totalUpdates} update tersedia";
                }
                else if (_baseTrayIcon is not null)
                {
                    _trayIcon.Icon = _baseTrayIcon;
                    _trayIcon.ToolTipText = "UniDevUI v2";
                }
            }
            catch
            {
                // Ignore icon update error if shell tray is busy.
            }
        }

        if (sendDesktopNotification && totalUpdates > 0 && !string.IsNullOrWhiteSpace(summary))
        {
            WindowsNotificationService.ShowDesktopNotification(
                $"UniDevUI v2 — {totalUpdates} Update Tersedia",
                summary);
        }
    }

    private void ShutdownApplication(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (_mainWindow is not null)
        {
            _mainWindow.AllowApplicationExit = true;
            _mainWindow.Close();
        }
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
