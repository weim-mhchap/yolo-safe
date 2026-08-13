using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YoloSafe.App.Models;
using YoloSafe.App.Services;

namespace YoloSafe.App.ViewModels;

public partial class LiveMonitorViewModel : ObservableObject
{
    private readonly IPipelineController _controller;
    private readonly IUiDispatcher _dispatcher;
    private readonly string _modelStatus;
    private readonly object _previewGate = new();
    private PreviewData? _latestPreview;
    private bool _previewDispatchScheduled;
    private int _connectInProgress;

    [ObservableProperty] private bool isConnected;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isDetectionAvailable;
    [ObservableProperty] private string videoStatus = "未连接";
    [ObservableProperty] private string runtimeDevice = "尚未初始化";
    [ObservableProperty] private string persistentError = string.Empty;
    [ObservableProperty] private ImageSource? previewImage;
    [ObservableProperty] private int frameWidth = 16;
    [ObservableProperty] private int frameHeight = 9;
    [ObservableProperty] private bool hasPreview;
    [ObservableProperty] private double previewFps;
    [ObservableProperty] private double inferenceFps;
    [ObservableProperty] private double averageLatencyMs;
    [ObservableProperty] private double p95LatencyMs;
    [ObservableProperty] private double endToEndMs;
    [ObservableProperty] private int queueDepth;
    [ObservableProperty] private long droppedFrames;
    [ObservableProperty] private bool isHorizontallyMirrored;
    [ObservableProperty] private double previewScaleX = 1;

    public LiveMonitorViewModel(
        IPipelineController controller,
        IUiDispatcher dispatcher,
        bool detectionAvailable,
        string modelStatus,
        bool isHorizontallyMirrored = false)
    {
        _controller = controller;
        _dispatcher = dispatcher;
        _modelStatus = modelStatus;
        IsDetectionAvailable = detectionAvailable;
        IsHorizontallyMirrored = isHorizontallyMirrored;
        PersistentError = detectionAvailable ? string.Empty : modelStatus;
        controller.PreviewAvailable += OnPreview;
        controller.OverlayAvailable += OnOverlay;
        controller.AlarmRaised += OnAlarm;
        controller.HealthChanged += OnHealth;
        controller.MetricsChanged += OnMetrics;
    }

    public ObservableCollection<OverlayItem> Overlays { get; } = [];
    public ObservableCollection<AlarmCard> RecentAlarms { get; } = [];

    partial void OnIsHorizontallyMirroredChanged(bool value) => PreviewScaleX = value ? -1 : 1;

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        if (Interlocked.Exchange(ref _connectInProgress, 1) != 0) return;
        IsBusy = true;
        RefreshCommands();
        try
        {
            await _controller.StartAsync();
            IsConnected = true;
            VideoStatus = IsDetectionAvailable ? "监控运行中" : "仅视频预览（检测不可用）";
            if (!IsDetectionAvailable) PersistentError = _modelStatus;
        }
        catch (Exception exception)
        {
            PersistentError = $"连接失败：{exception.Message}";
            VideoStatus = "连接失败";
        }
        finally
        {
            Interlocked.Exchange(ref _connectInProgress, 0);
            IsBusy = false;
            RefreshCommands();
        }
    }

    private bool CanConnect() => !IsBusy && !IsConnected;

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        VideoStatus = "正在断开…";
        RefreshCommands();
        try
        {
            // OpenCV capture release and ONNX session disposal can block synchronously before
            // their Task is returned. Keep that native cleanup away from the WPF dispatcher.
            await Task.Run(
                () => _controller.StopAsync(cancellationToken),
                CancellationToken.None);
        }
        finally
        {
            IsConnected = false;
            IsBusy = false;
            VideoStatus = "已断开";
            RefreshCommands();
        }
    }

    private bool CanDisconnect() => !IsBusy && IsConnected;

    private void RefreshCommands()
    {
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
    }

    private void OnPreview(PreviewData preview)
    {
        lock (_previewGate)
        {
            _latestPreview = preview;
            if (_previewDispatchScheduled) return;
            _previewDispatchScheduled = true;
        }
        _dispatcher.Post(RenderLatestPreview);
    }

    private void RenderLatestPreview()
    {
        PreviewData? preview;
        lock (_previewGate)
        {
            preview = _latestPreview;
            _latestPreview = null;
            _previewDispatchScheduled = false;
        }
        if (preview is null) return;

        var bitmap = BitmapSource.Create(preview.Width, preview.Height, 96, 96, PixelFormats.Bgr24, null,
            preview.BgrPixels.ToArray(), checked(preview.Width * 3));
        bitmap.Freeze();
        FrameWidth = preview.Width;
        FrameHeight = preview.Height;
        PreviewImage = bitmap;
        HasPreview = true;
    }

    private void OnOverlay(OverlayData overlay) => _dispatcher.Post(() =>
    {
        Overlays.Clear();
        foreach (var item in overlay.Boxes)
        {
            Overlays.Add(new OverlayItem(item.Label, item.TrackId is null ? string.Empty : $"T{item.TrackId}",
                item.X, item.Y, item.Width, item.Height, item.State));
        }
    });

    private void OnAlarm(AlarmData alarm) => _dispatcher.Post(() =>
    {
        RecentAlarms.Insert(0, new AlarmCard(alarm.Event.EventId, alarm.Event.ViolationType,
            alarm.Event.TriggeredAt, alarm.Event.MaximumConfidence, alarm.Event.SnapshotRelativePath,
            alarm.Event.EvidenceSaved ? "截图已保存" : "证据保存失败"));
        while (RecentAlarms.Count > 30) RecentAlarms.RemoveAt(RecentAlarms.Count - 1);
    });

    private void OnHealth(RuntimeHealth health) => _dispatcher.Post(() =>
    {
        if (health.Component.Equals("Video", StringComparison.OrdinalIgnoreCase)) VideoStatus = health.Detail;
        if (health.Component.Equals("Inference", StringComparison.OrdinalIgnoreCase))
        {
            RuntimeDevice = health.Detail;
            if (health.Detail.Contains("仅预览", StringComparison.Ordinal)) IsDetectionAvailable = false;
        }
        if (health.State is RuntimeHealthState.Degraded or RuntimeHealthState.Unknown) PersistentError = health.Detail;
        else if (health.Component.Equals("Pipeline", StringComparison.OrdinalIgnoreCase) && PersistentError.StartsWith("连接失败", StringComparison.Ordinal)) PersistentError = string.Empty;
    });

    private void OnMetrics(RuntimeMetrics metrics) => _dispatcher.Post(() =>
    {
        PreviewFps = metrics.PreviewFps;
        InferenceFps = metrics.InferenceFps;
        AverageLatencyMs = metrics.AverageLatencyMs;
        P95LatencyMs = metrics.P95LatencyMs;
        EndToEndMs = metrics.EndToEndMs;
        QueueDepth = metrics.QueueDepth;
        DroppedFrames = metrics.DroppedFrames;
    });
}
