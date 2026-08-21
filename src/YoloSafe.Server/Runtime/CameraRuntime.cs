using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using YoloSafe.Core.Models;
using YoloSafe.Infrastructure.Pipeline;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Runtime;

public sealed class CameraRuntime : IAsyncDisposable
{
    private readonly CameraConfigurationDto _camera;
    private readonly DetectionPipeline _pipeline;
    private readonly JpegFrameEncoder _encoder;
    private readonly ServerOptions _options;
    private readonly ILogger<CameraRuntime> _logger;
    private readonly Func<CameraRuntime, Task> _idleCallback;
    private readonly Channel<PreviewFrame> _previewFrames = Channel.CreateBounded<PreviewFrame>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        SingleWriter = true,
        FullMode = BoundedChannelFullMode.DropOldest
    });
    private readonly ConcurrentDictionary<Guid, Channel<CameraStreamPacket>> _subscribers = new();
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly object _snapshotGate = new();
    private CancellationTokenSource? _runCancellation;
    private CancellationTokenSource? _idleCancellation;
    private Task? _encoderTask;
    private PipelineOverlay? _overlay;
    private CameraStreamPacket? _latestPacket;
    private CameraRuntimeSnapshot _snapshot = CameraRuntimeSnapshot.Offline("等待视频运行时启动");
    private long _lastEncodedTimestamp;
    private long _subscriberDroppedFrames;
    private DateTimeOffset _lastMetricsLogAt;
    private bool _started;
    private bool _stopped;

    public CameraRuntime(
        CameraConfigurationDto camera,
        DetectionRuntimeParts parts,
        JpegFrameEncoder encoder,
        ServerOptions options,
        ILogger<CameraRuntime> logger,
        Func<CameraRuntime, Task> idleCallback)
    {
        _camera = camera;
        _pipeline = parts.Pipeline;
        _encoder = encoder;
        _options = options;
        _logger = logger;
        _idleCallback = idleCallback;
        ModelStatus = parts.ModelStatus;
    }

    public string CameraId => _camera.Id;
    public string ModelStatus { get; }
    public int SubscriberCount => _subscribers.Count;

    public CameraRuntimeSnapshot Snapshot
    {
        get { lock (_snapshotGate) return _snapshot; }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (_started) return;
            if (_stopped) throw new InvalidOperationException("A stopped camera runtime cannot be restarted.");
            _runCancellation = new CancellationTokenSource();
            _pipeline.PreviewAvailable += OnPreviewAvailable;
            _pipeline.OverlayAvailable += OnOverlayAvailable;
            _pipeline.HealthChanged += OnHealthChanged;
            _pipeline.MetricsChanged += OnMetricsChanged;
            _encoderTask = Task.Run(() => EncodeLoopAsync(_runCancellation.Token), CancellationToken.None);
            SetStatus("connecting", "正在打开视频源");
            await _pipeline.StartAsync(_runCancellation.Token);
            _started = true;
            _logger.LogInformation(
                "Camera runtime started CameraId={CameraId} SourceType={SourceType} DeviceIndex={DeviceIndex} ModelStatus={ModelStatus}",
                _camera.Id, _camera.SourceType, _camera.DeviceIndex, ModelStatus);
        }
        catch
        {
            _runCancellation?.Cancel();
            _previewFrames.Writer.TryComplete();
            UnsubscribePipelineEvents();
            throw;
        }
        finally { _lifecycle.Release(); }
    }

    public async Task<CameraStreamSubscription> SubscribeAsync(CancellationToken cancellationToken)
    {
        await StartAsync(cancellationToken);
        _idleCancellation?.Cancel();
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<CameraStreamPacket>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
        if (!_subscribers.TryAdd(id, channel)) throw new InvalidOperationException("Unable to register stream subscriber.");
        var latest = Volatile.Read(ref _latestPacket);
        if (latest is not null) channel.Writer.TryWrite(latest);
        _logger.LogInformation("Stream subscriber connected CameraId={CameraId} SubscriberId={SubscriberId} Subscribers={SubscriberCount}",
            CameraId, id, SubscriberCount);
        return new CameraStreamSubscription(channel.Reader, () => ReleaseSubscriberAsync(id));
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (_stopped) return;
            _stopped = true;
            _idleCancellation?.Cancel();
            _runCancellation?.Cancel();
            if (_started) await _pipeline.StopAsync(cancellationToken);
            _previewFrames.Writer.TryComplete();
            if (_encoderTask is not null)
            {
                try { await _encoderTask.WaitAsync(cancellationToken); }
                catch (OperationCanceledException) when (_runCancellation?.IsCancellationRequested == true) { }
            }
            foreach (var subscriber in _subscribers.Values) subscriber.Writer.TryComplete();
            _subscribers.Clear();
            UnsubscribePipelineEvents();
            SetStatus("offline", "视频运行时已停止");
            _logger.LogInformation("Camera runtime stopped CameraId={CameraId} DroppedFrames={DroppedFrames}",
                CameraId, Snapshot.DroppedFrames);
        }
        finally { _lifecycle.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _idleCancellation?.Dispose();
        _runCancellation?.Dispose();
        _lifecycle.Dispose();
    }

    private void OnPreviewAvailable(PreviewFrame frame)
    {
        var minimumInterval = Stopwatch.Frequency / Math.Clamp(_options.StreamFramesPerSecond, 1, 30);
        var now = Stopwatch.GetTimestamp();
        var previous = Interlocked.Read(ref _lastEncodedTimestamp);
        if (previous != 0 && now - previous < minimumInterval) return;
        Interlocked.Exchange(ref _lastEncodedTimestamp, now);
        _previewFrames.Writer.TryWrite(frame);
        if (Snapshot.State != "online") SetStatus("online", "视频流已连接");
    }

    private void OnOverlayAvailable(PipelineOverlay overlay)
    {
        lock (_snapshotGate)
        {
            _overlay = overlay;
            var boxes = MapBoxes(overlay.Detections);
            var state = _snapshot.State is "online" or "alarm"
                ? boxes.Any(box => string.Equals(box.Severity, "danger", StringComparison.OrdinalIgnoreCase))
                    ? "alarm"
                    : "online"
                : _snapshot.State;
            _snapshot = _snapshot with { Boxes = boxes, State = state };
        }
    }

    private void OnHealthChanged(PipelineHealth health)
    {
        var state = health.State switch
        {
            PipelineHealthState.Healthy => "online",
            PipelineHealthState.Degraded => "connecting",
            PipelineHealthState.Unknown => "offline",
            PipelineHealthState.Stopped => "offline",
            _ => "offline"
        };
        if (health.Component.Equals("Video", StringComparison.OrdinalIgnoreCase) || health.State == PipelineHealthState.Stopped)
            SetStatus(state, health.Detail);
        var level = health.State is PipelineHealthState.Unknown or PipelineHealthState.Degraded ? LogLevel.Warning : LogLevel.Information;
        _logger.Log(level, "Pipeline health CameraId={CameraId} Component={Component} State={State} Detail={Detail}",
            CameraId, health.Component, health.State, health.Detail);
    }

    private void OnMetricsChanged(PipelineMetrics metrics)
    {
        lock (_snapshotGate)
        {
            _snapshot = _snapshot with
            {
                PreviewFps = metrics.PreviewFps,
                InferenceFps = metrics.InferenceFps,
                LatencyMs = metrics.EndToEndAge.TotalMilliseconds,
                DroppedFrames = metrics.DroppedFrames + Interlocked.Read(ref _subscriberDroppedFrames),
                QueueDepth = metrics.QueueDepth
            };
        }
        var now = DateTimeOffset.UtcNow;
        if (now - _lastMetricsLogAt < TimeSpan.FromSeconds(10)) return;
        _lastMetricsLogAt = now;
        _logger.LogInformation(
            "Camera metrics CameraId={CameraId} PreviewFps={PreviewFps:F2} InferenceFps={InferenceFps:F2} LatencyMs={LatencyMs:F1} DroppedFrames={DroppedFrames} QueueDepth={QueueDepth} Subscribers={Subscribers}",
            CameraId, metrics.PreviewFps, metrics.InferenceFps, metrics.EndToEndAge.TotalMilliseconds,
            metrics.DroppedFrames + Interlocked.Read(ref _subscriberDroppedFrames), metrics.QueueDepth, SubscriberCount);
    }

    private async Task EncodeLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var frame in _previewFrames.Reader.ReadAllAsync(cancellationToken))
            {
                try
                {
                    var jpeg = _encoder.Encode(frame);
                    PipelineOverlay? overlay;
                    CameraRuntimeSnapshot snapshot;
                    lock (_snapshotGate) { overlay = _overlay; snapshot = _snapshot; }
                    var boxes = overlay is not null && overlay.FrameId <= frame.FrameId && frame.SourceTimestamp - overlay.SourceTimestamp <= TimeSpan.FromSeconds(1)
                        ? MapBoxes(overlay.Detections) : Array.Empty<DetectionBoxDto>();
                    var metadata = new StreamFrameMetadataDto(
                        "frame", frame.FrameId, frame.CapturedAt, frame.Width, frame.Height, boxes,
                        snapshot.PreviewFps, snapshot.InferenceFps, snapshot.LatencyMs, snapshot.DroppedFrames);
                    var packet = new CameraStreamPacket(metadata, jpeg);
                    Volatile.Write(ref _latestPacket, packet);
                    foreach (var subscriber in _subscribers.Values)
                        if (!subscriber.Writer.TryWrite(packet)) Interlocked.Increment(ref _subscriberDroppedFrames);
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(exception, "Preview encode failed CameraId={CameraId} FrameId={FrameId}", CameraId, frame.FrameId);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private ValueTask ReleaseSubscriberAsync(Guid id)
    {
        if (_subscribers.TryRemove(id, out var channel)) channel.Writer.TryComplete();
        _logger.LogInformation("Stream subscriber disconnected CameraId={CameraId} SubscriberId={SubscriberId} Subscribers={SubscriberCount}",
            CameraId, id, SubscriberCount);
        if (SubscriberCount == 0) ScheduleIdleShutdown();
        return ValueTask.CompletedTask;
    }

    private void ScheduleIdleShutdown()
    {
        _idleCancellation?.Cancel();
        _idleCancellation?.Dispose();
        _idleCancellation = new CancellationTokenSource();
        var token = _idleCancellation.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(_options.RuntimeIdleSeconds, 1, 300)), token);
                if (SubscriberCount == 0) await _idleCallback(this);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception exception) { _logger.LogError(exception, "Idle shutdown failed CameraId={CameraId}", CameraId); }
        }, CancellationToken.None);
    }

    private void SetStatus(string state, string detail)
    {
        lock (_snapshotGate) _snapshot = _snapshot with { State = state, Detail = detail };
    }

    private void UnsubscribePipelineEvents()
    {
        _pipeline.PreviewAvailable -= OnPreviewAvailable;
        _pipeline.OverlayAvailable -= OnOverlayAvailable;
        _pipeline.HealthChanged -= OnHealthChanged;
        _pipeline.MetricsChanged -= OnMetricsChanged;
    }

    private static DetectionBoxDto[] MapBoxes(IReadOnlyList<Detection> detections) => detections.Select((detection, index) =>
    {
        var label = detection.Label;
        var normalized = label.ToLowerInvariant();
        var severity = normalized is "phone" or "head" or "no-mask" or "no-vest" ? "danger" : "warning";
        return new DetectionBoxDto($"{index}-{label}", label, detection.Confidence,
            detection.Bounds.X * 100, detection.Bounds.Y * 100,
            detection.Bounds.Width * 100, detection.Bounds.Height * 100, severity);
    }).ToArray();
}
