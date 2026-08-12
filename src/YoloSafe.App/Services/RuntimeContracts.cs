using YoloSafe.Core.Models;

namespace YoloSafe.App.Services;

public enum RuntimeHealthState { Healthy, Degraded, Unknown, Stopped }

public sealed record PreviewData(long FrameId, DateTimeOffset CapturedAt, int Width, int Height, ReadOnlyMemory<byte> BgrPixels);
public sealed record OverlayBox(string Label, int? TrackId, float X, float Y, float Width, float Height, string State);
public sealed record OverlayData(long FrameId, DateTimeOffset SourceTimestamp, IReadOnlyList<OverlayBox> Boxes);
public sealed record AlarmData(AlarmEvent Event, string? EvidenceError);
public sealed record RuntimeHealth(string Component, RuntimeHealthState State, string Detail);
public sealed record RuntimeMetrics(double PreviewFps, double InferenceFps, double AverageLatencyMs, double P95LatencyMs, int QueueDepth, long DroppedFrames, double EndToEndMs);

public interface IUiDispatcher
{
    void Post(Action action);
}

public sealed class ImmediateUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();
}

public sealed class WpfUiDispatcher(System.Windows.Threading.Dispatcher dispatcher) : IUiDispatcher
{
    public void Post(Action action)
    {
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }
}

public interface IPipelineController
{
    event Action<PreviewData>? PreviewAvailable;
    event Action<OverlayData>? OverlayAvailable;
    event Action<AlarmData>? AlarmRaised;
    event Action<RuntimeHealth>? HealthChanged;
    event Action<RuntimeMetrics>? MetricsChanged;
    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}

public interface IShutdownStep
{
    Task StopAsync(CancellationToken cancellationToken = default);
}

public sealed class ApplicationLifecycle(
    IShutdownStep pipeline,
    IShutdownStep retention,
    IShutdownStep database)
{
    private int _stopped;

    public async Task ShutdownAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        Exception? firstFailure = null;
        foreach (var step in new[] { pipeline, retention, database })
        {
            try { await step.StopAsync(cancellationToken); }
            catch (Exception exception) { firstFailure ??= exception; }
        }
        if (firstFailure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFailure).Throw();
    }
}
