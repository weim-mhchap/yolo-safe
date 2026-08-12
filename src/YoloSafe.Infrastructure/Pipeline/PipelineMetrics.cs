namespace YoloSafe.Infrastructure.Pipeline;

/// <summary>Thread-safe rolling metrics for one process lifetime.</summary>
public sealed class PipelineMetrics
{
    private readonly object _gate = new();
    private readonly Queue<double> _latencies = new();
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private long _previewFrames;
    private long _processedFrames;

    public long PreviewFrames => Interlocked.Read(ref _previewFrames);

    public long ProcessedFrames => Interlocked.Read(ref _processedFrames);

    public long DroppedFrames { get; internal set; }

    public int QueueDepth { get; internal set; }

    public TimeSpan EndToEndAge { get; internal set; }

    public double PreviewFps => PerSecond(PreviewFrames);

    public double InferenceFps => PerSecond(ProcessedFrames);

    public TimeSpan AverageInferenceLatency
    {
        get
        {
            lock (_gate) return _latencies.Count == 0 ? TimeSpan.Zero : TimeSpan.FromMilliseconds(_latencies.Average());
        }
    }

    public TimeSpan P95InferenceLatency
    {
        get
        {
            lock (_gate)
            {
                if (_latencies.Count == 0) return TimeSpan.Zero;
                var ordered = _latencies.Order().ToArray();
                var index = Math.Clamp((int)Math.Ceiling(ordered.Length * .95) - 1, 0, ordered.Length - 1);
                return TimeSpan.FromMilliseconds(ordered[index]);
            }
        }
    }

    internal void RecordPreview() => Interlocked.Increment(ref _previewFrames);

    internal void RecordInference(TimeSpan latency)
    {
        Interlocked.Increment(ref _processedFrames);
        lock (_gate)
        {
            _latencies.Enqueue(latency.TotalMilliseconds);
            while (_latencies.Count > 256) _latencies.Dequeue();
        }
    }

    private double PerSecond(long count)
    {
        var seconds = Math.Max(.001, (DateTimeOffset.UtcNow - _startedAt).TotalSeconds);
        return count / seconds;
    }
}
