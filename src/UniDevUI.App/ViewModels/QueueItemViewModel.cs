using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniDevUI.App.Services;
using UniDevUI.Core.Services;

namespace UniDevUI.App.ViewModels;

public sealed record AutoCheckIntervalOption(int Minutes, string Label);
public sealed record CargoBuildJobsOption(int Jobs, string Label);

public sealed partial class QueueItemViewModel : ObservableObject
{
    private readonly Action<QueueItemViewModel> _onCancel;

    public QueueItemViewModel(
        string key,
        string title,
        string operationLabel,
        Action<QueueItemViewModel> onCancel,
        Bitmap? initialIcon = null,
        string manager = "",
        string packageId = "",
        string iconUrl = "")
    {
        Key = key;
        Title = title;
        OperationLabel = operationLabel;
        _onCancel = onCancel;
        IconMonogram = IconDatabaseService.BuildMonogram(title, packageId);
        _iconBitmap = initialIcon;

        if (_iconBitmap is null && (!string.IsNullOrWhiteSpace(packageId) || !string.IsNullOrWhiteSpace(title)))
        {
            _ = LoadIconAsync(manager, packageId, title, iconUrl);
        }
        else if (_iconBitmap is null)
        {
            _iconBitmap = AppIconCacheService.Default.GetDefaultAppIcon();
        }
    }

    public string Key { get; }
    public string Title { get; }
    public string OperationLabel { get; }
    public string IconMonogram { get; }

    [ObservableProperty]
    private Bitmap? _iconBitmap;

    public bool HasIconBitmap => IconBitmap is not null;
    public bool ShowIconFallback => IconBitmap is null;

    partial void OnIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasIconBitmap));
        OnPropertyChanged(nameof(ShowIconFallback));
    }

    private async Task LoadIconAsync(string manager, string packageId, string title, string iconUrl)
    {
        var bmp = await AppIconCacheService.Default
            .GetPackageIconAsync(manager, packageId, title, iconUrl)
            .ConfigureAwait(false);
        if (bmp is not null)
        {
            Dispatcher.UIThread.Post(() => IconBitmap = bmp);
        }
    }

    [ObservableProperty]
    private string _status = "queued"; // "queued" | "running" | "done" | "failed" | "cancelled"

    [ObservableProperty]
    private string _statusText = "Queued...";

    [ObservableProperty]
    private double _percent;

    [ObservableProperty]
    private bool _isIndeterminate = true;

    [ObservableProperty]
    private string _transferText = string.Empty;

    public bool IsQueued => Status == "queued";
    public bool IsRunning => Status == "running";
    public bool IsDone => Status == "done";
    public bool IsFailed => Status is "failed" or "cancelled";
    public bool CanCancel => Status is "queued" or "running";

    partial void OnStatusChanged(string value)
    {
        OnPropertyChanged(nameof(IsQueued));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(CanCancel));
    }

    [RelayCommand]
    private void Cancel() => _onCancel(this);
}
