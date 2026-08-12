using System.Threading.Channels;

namespace YoloSafe.Infrastructure.Video;

/// <summary>A capacity-one latest-value slot. Replaced frames are disposed immediately.</summary>
public sealed class LatestFrameBuffer : IAsyncDisposable
{
    private readonly object _gate = new();
    private TaskCompletionSource _available = NewSignal();
    private VideoFrame? _latest;
    private bool _completed;
    private long _droppedFrames;

    public long DroppedFrames => Interlocked.Read(ref _droppedFrames);

    public int QueueDepth
    {
        get
        {
            lock (_gate) return _latest is null ? 0 : 1;
        }
    }

    public void Publish(VideoFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        VideoFrame? dropped;
        lock (_gate)
        {
            if (_completed)
            {
                frame.Dispose();
                throw new InvalidOperationException("The latest-frame buffer is complete.");
            }

            dropped = _latest;
            _latest = frame;
            if (dropped is not null) Interlocked.Increment(ref _droppedFrames);
            _available.TrySetResult();
        }

        dropped?.Dispose();
    }

    public async ValueTask<VideoFrame> ReadLatestAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            Task waitTask;
            lock (_gate)
            {
                if (_latest is { } frame)
                {
                    _latest = null;
                    _available = NewSignal();
                    return frame;
                }

                if (_completed) throw new ChannelClosedException();
                waitTask = _available.Task;
            }

            await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public void Complete()
    {
        lock (_gate)
        {
            _completed = true;
            _available.TrySetResult();
        }
    }

    public ValueTask DisposeAsync()
    {
        VideoFrame? remaining;
        lock (_gate)
        {
            if (!_completed)
            {
                _completed = true;
                _available.TrySetResult();
            }
            remaining = _latest;
            _latest = null;
        }

        remaining?.Dispose();
        return ValueTask.CompletedTask;
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
