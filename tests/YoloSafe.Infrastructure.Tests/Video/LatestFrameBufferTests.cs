using System.Buffers;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Tests.Video;

public sealed class LatestFrameBufferTests
{
    [Fact]
    public async Task Publish_ReplacesAndDisposesUnconsumedFrame_ThenReturnsNewest()
    {
        var firstOwner = new TrackingMemoryOwner(3);
        var secondOwner = new TrackingMemoryOwner(3);
        await using var buffer = new LatestFrameBuffer();

        buffer.Publish(new VideoFrame(1, DateTimeOffset.UnixEpoch, 1, 1, firstOwner));
        buffer.Publish(new VideoFrame(2, DateTimeOffset.UnixEpoch.AddSeconds(1), 1, 1, secondOwner));

        using var latest = await buffer.ReadLatestAsync(default);

        Assert.Equal(2, latest.Id);
        Assert.True(firstOwner.IsDisposed);
        Assert.False(secondOwner.IsDisposed);
        Assert.Equal(1, buffer.DroppedFrames);
        Assert.Equal(0, buffer.QueueDepth);
    }

    [Fact]
    public void ToRgbImageFrame_ConvertsOpenCvBgrPixels()
    {
        using var frame = VideoFrame.CopyFromBgr(1, DateTimeOffset.UnixEpoch, 2, 1, [3, 2, 1, 30, 20, 10]);

        var rgb = frame.ToRgbImageFrame();

        Assert.Equal(new byte[] { 1, 2, 3, 10, 20, 30 }, rgb.Pixels.ToArray());
    }

    [Fact]
    public void Constructor_DisposesTransferredOwnerWhenBufferIsTooShort()
    {
        var owner = new TrackingMemoryOwner(2);

        Assert.Throws<ArgumentException>(() => new VideoFrame(1, DateTimeOffset.UnixEpoch, 1, 1, owner));

        Assert.True(owner.IsDisposed);
    }

    private sealed class TrackingMemoryOwner(int length) : IMemoryOwner<byte>
    {
        public Memory<byte> Memory { get; } = new byte[length];

        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
