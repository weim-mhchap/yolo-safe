using YoloSafe.Core.Models;
using YoloSafe.Infrastructure.Pipeline;

namespace YoloSafe.App.Services;

public sealed record PipelineFactoryResult(DetectionPipeline Pipeline, IReadOnlyList<RuntimeHealth> InitialHealth);

/// <summary>Creates one Task 2 pipeline per connection because each pipeline has a bounded single-use lifecycle.</summary>
public sealed class PipelineController(
    Func<PipelineFactoryResult> factory,
    IReadOnlyDictionary<string, TimeSpan>? triggerDurations = null) : IPipelineController, IShutdownStep
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IReadOnlyDictionary<string, TimeSpan> _triggerDurations = triggerDurations
        ?? new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _candidateSince = new(StringComparer.Ordinal);
    private DetectionPipeline? _pipeline;

    public event Action<PreviewData>? PreviewAvailable;
    public event Action<OverlayData>? OverlayAvailable;
    public event Action<AlarmData>? AlarmRaised;
    public event Action<RuntimeHealth>? HealthChanged;
    public event Action<RuntimeMetrics>? MetricsChanged;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_pipeline is not null) throw new InvalidOperationException("视频源已经连接。");
            var created = factory();
            _pipeline = created.Pipeline;
            Subscribe(_pipeline);
            foreach (var health in created.InitialHealth) HealthChanged?.Invoke(health);
            try { await _pipeline.StartAsync(cancellationToken); }
            catch
            {
                Unsubscribe(_pipeline);
                await _pipeline.DisposeAsync();
                _pipeline = null;
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_pipeline is null) return;
            var pipeline = _pipeline;
            _pipeline = null;
            Unsubscribe(pipeline);
            await pipeline.StopAsync(cancellationToken);
            _candidateSince.Clear();
        }
        finally { _gate.Release(); }
    }

    private void Subscribe(DetectionPipeline pipeline)
    {
        pipeline.PreviewAvailable += OnPreview;
        pipeline.OverlayAvailable += OnOverlay;
        pipeline.AlarmRaised += OnAlarm;
        pipeline.HealthChanged += OnHealth;
        pipeline.MetricsChanged += OnMetrics;
    }

    private void Unsubscribe(DetectionPipeline pipeline)
    {
        pipeline.PreviewAvailable -= OnPreview;
        pipeline.OverlayAvailable -= OnOverlay;
        pipeline.AlarmRaised -= OnAlarm;
        pipeline.HealthChanged -= OnHealth;
        pipeline.MetricsChanged -= OnMetrics;
    }

    private void OnPreview(PreviewFrame frame) => PreviewAvailable?.Invoke(
        new PreviewData(frame.FrameId, frame.CapturedAt, frame.Width, frame.Height, frame.BgrPixels.ToArray()));

    private void OnOverlay(PipelineOverlay overlay)
    {
        var boxes = new List<OverlayBox>();
        foreach (var person in overlay.TrackedPeople)
        {
            var keyPrefix = $"{person.TrackId}:";
            var candidate = overlay.EvidenceByTrackAndViolation
                .FirstOrDefault(item => item.Key.StartsWith(keyPrefix, StringComparison.Ordinal) && item.Value.State == EvidenceState.Candidate);
            string state;
            if (!string.IsNullOrEmpty(candidate.Key))
            {
                if (!_candidateSince.TryGetValue(candidate.Key, out var since))
                {
                    since = overlay.SourceTimestamp;
                    _candidateSince[candidate.Key] = since;
                }
                var violation = candidate.Key[keyPrefix.Length..];
                var threshold = _triggerDurations.TryGetValue(violation, out var duration) ? duration : TimeSpan.Zero;
                var remaining = Math.Max(0, (threshold - (overlay.SourceTimestamp - since)).TotalSeconds);
                state = $"候选 {remaining:F1}s";
            }
            else
            {
                foreach (var key in _candidateSince.Keys.Where(key => key.StartsWith(keyPrefix, StringComparison.Ordinal)).ToArray())
                    _candidateSince.Remove(key);
                state = "跟踪中";
            }
            var bounds = person.Person.Bounds;
            boxes.Add(new OverlayBox("person", person.TrackId, bounds.X, bounds.Y, bounds.Width, bounds.Height, state));
        }
        foreach (var detection in overlay.Detections.Where(item => !item.Label.Equals("person", StringComparison.OrdinalIgnoreCase)))
        {
            boxes.Add(new OverlayBox(detection.Label, null, detection.Bounds.X, detection.Bounds.Y,
                detection.Bounds.Width, detection.Bounds.Height, "Detected"));
        }
        OverlayAvailable?.Invoke(new OverlayData(overlay.FrameId, overlay.SourceTimestamp, boxes));
    }

    private void OnAlarm(PipelineAlarm alarm) => AlarmRaised?.Invoke(new AlarmData(alarm.Event, alarm.EvidenceError));
    private void OnHealth(PipelineHealth health) => HealthChanged?.Invoke(new RuntimeHealth(
        health.Component, Enum.Parse<RuntimeHealthState>(health.State.ToString()), health.Detail));
    private void OnMetrics(PipelineMetrics metrics) => MetricsChanged?.Invoke(new RuntimeMetrics(
        metrics.PreviewFps, metrics.InferenceFps, metrics.AverageInferenceLatency.TotalMilliseconds,
        metrics.P95InferenceLatency.TotalMilliseconds, metrics.QueueDepth, metrics.DroppedFrames,
        metrics.EndToEndAge.TotalMilliseconds));
}
