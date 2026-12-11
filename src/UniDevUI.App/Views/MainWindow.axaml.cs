using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UniDevUI.App.ViewModels;

namespace UniDevUI.App.Views;

public partial class MainWindow : Window
{
    private double _lastNormalWidth = 1280;
    private double _lastNormalHeight = 820;
    private MainWindowViewModel? _subscribedVm;
    private bool _terminalScrollScheduled;

    public bool AllowApplicationExit { get; set; }

    public MainWindow()
    {
        InitializeComponent();

        DataContextChanged += (_, _) =>
        {
            DetachViewModelHandlers();

            if (DataContext is MainWindowViewModel vm)
            {
                _subscribedVm = vm;
                vm.PickFolderAsync = PickFolderWithStorageProviderAsync;
                vm.ScrollSearchResultsToTop = ScrollSearchListToTop;
                vm.CopyTextToClipboard = text =>
                {
                    _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text);
                };
                vm.TerminalLogs.CollectionChanged += OnTerminalLogsCollectionChanged;
                vm.PropertyChanged += OnViewModelPropertyChanged;

                if (vm.InitialWindowWidth >= 1000 && vm.InitialWindowHeight >= 620)
                {
                    _lastNormalWidth = vm.InitialWindowWidth;
                    _lastNormalHeight = vm.InitialWindowHeight;
                    Width = _lastNormalWidth;
                    Height = _lastNormalHeight;
                }
            }
        };

        Closed += (_, _) => DetachViewModelHandlers();

        Opened += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm && vm.InitialWindowMaximized)
            {
                WindowState = WindowState.Maximized;
                vm.IsWindowMaximized = true;
            }
        };

        Closing += (_, e) =>
        {
            if (DataContext is MainWindowViewModel vm)
            {
                var isMax = WindowState == WindowState.Maximized;
                if (!isMax && Bounds.Width >= 1000 && Bounds.Height >= 620)
                {
                    _lastNormalWidth = Bounds.Width;
                    _lastNormalHeight = Bounds.Height;
                }
                vm.SaveWindowState(isMax, _lastNormalWidth, _lastNormalHeight);

                if (!AllowApplicationExit && vm.CloseToTray)
                {
                    e.Cancel = true;
                    Hide();
                    return;
                }
            }

            if (!AllowApplicationExit && Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            {
                AllowApplicationExit = true;
                Dispatcher.UIThread.Post(() => desktop.Shutdown());
            }
        };

        PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty && WindowState == WindowState.Normal && Bounds.Width >= 1000 && Bounds.Height >= 620)
            {
                _lastNormalWidth = Bounds.Width;
                _lastNormalHeight = Bounds.Height;
            }

            if (e.Property == WindowStateProperty && DataContext is MainWindowViewModel vm)
            {
                vm.IsWindowMaximized = WindowState == WindowState.Maximized;
            }
        };
    }

    private void DetachViewModelHandlers()
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.TerminalLogs.CollectionChanged -= OnTerminalLogsCollectionChanged;
            _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedVm = null;
        }
    }

    private void OnTerminalLogsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        ScrollTerminalToBottom();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs pe)
    {
        if (pe.PropertyName == nameof(MainWindowViewModel.ShowTerminalBody) &&
            _subscribedVm is { ShowTerminalBody: true })
        {
            ScrollTerminalToBottom();
        }
    }

    private void ScrollTerminalToBottom()
    {
        if (_terminalScrollScheduled)
        {
            return;
        }
        _terminalScrollScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _terminalScrollScheduled = false;
            TerminalScrollViewer.Offset = new Vector(0, Math.Max(0, TerminalScrollViewer.Extent.Height - TerminalScrollViewer.Viewport.Height));
        }, DispatcherPriority.Background);
    }

    private void ScrollSearchListToTop()
    {
        Dispatcher.UIThread.Post(() =>
        {
            var sv = SearchResultsListBox.FindDescendantOfType<ScrollViewer>();
            if (sv is not null)
            {
                sv.Offset = new Vector(0, 0);
            }
        }, DispatcherPriority.Background);
    }

    private async Task<string?> PickFolderWithStorageProviderAsync(string title, string initialPath)
    {
        IStorageFolder? suggested = null;
        if (!string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath))
        {
            suggested = await StorageProvider.TryGetFolderFromPathAsync(initialPath);
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = suggested,
        });

        return folders.Count > 0 ? folders[0].Path.LocalPath : null;
    }

    private void OnTopbarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>(true) is not null)
        {
            return;
        }
        if (e.ClickCount == 2 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            ToggleMaximize();
            return;
        }
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeClick(object? sender, RoutedEventArgs e)
    {
        ToggleMaximize();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }
}
