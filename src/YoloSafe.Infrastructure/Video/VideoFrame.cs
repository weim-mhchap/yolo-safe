using System.Buffers;
using YoloSafe.Infrastructure.Inference;

namespace YoloSafe.Infrastructure.Video;

/// <summary>Owns one tightly packed OpenCV BGR frame until explicitly disposed.</summary>
public sealed class VideoFrame : IDisposable
{
    private IMemoryOwner<byte>? _owner;

    public VideoFrame(
        long id,
        DateTimeOffset sourceTimestamp,
        int width,
        int height,
        IMemoryOwner<byte> owner,
        DateTimeOffset? capturedAt = null,
        TimeSpan? mediaPosition = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        int length;
        try
        {
            if (id < 0) throw new ArgumentOutOfRangeException(nameof(id));
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            length = checked(width * height * 3);
            if (owner.Memory.Length < length)
            {
                throw new ArgumentException("The frame owner does not contain enough BGR bytes.", nameof(owner));
            }
        }
        catch
        {
            owner.Dispose();
            throw;
        }

        Id = id;
        SourceTimestamp = sourceTimestamp;
        CapturedAt = capturedAt ?? sourceTimestamp;
        MediaPosition = mediaPosition;
        Width = width;
        Height = height;
        Length = length;
        _owner = owner;
    }

    public long Id { get; }

    public DateTimeOffset SourceTimestamp { get; }

    public DateTimeOffset CapturedAt { get; }

    public TimeSpan? MediaPosition { get; }

    public int Width { get; }

    public int Height { get; }

    public int Length { get; }

    public ReadOnlyMemory<byte> BgrPixels => (_owner ?? throw new ObjectDisposedException(nameof(VideoFrame))).Memory[..Length];

    public static VideoFrame CopyFromBgr(
        long id,
        DateTimeOffset sourceTimestamp,
        int width,
        int height,
        ReadOnlySpan<byte> bgrPixels,
        DateTimeOffset? capturedAt = null,
        TimeSpan? mediaPosition = null)
    {
        var length = checked(width * height * 3);
        if (bgrPixels.Length != length)
        {
            throw new ArgumentException("BGR data must be tightly packed with three bytes per pixel.", nameof(bgrPixels));
        }

        var owner = MemoryPool<byte>.Shared.Rent(length);
        bgrPixels.CopyTo(owner.Memory.Span);
        return new VideoFrame(id, sourceTimestamp, width, height, owner, capturedAt, mediaPosition);
    }

    public RgbImageFrame ToRgbImageFrame()
    {
        var source = BgrPixels.Span;
        var rgb = new byte[Length];
        for (var offset = 0; offset < source.Length; offset += 3)
        {
            rgb[offset] = source[offset + 2];
            rgb[offset + 1] = source[offset + 1];
            rgb[offset + 2] = source[offset];
        }

        return new RgbImageFrame(Width, Height, rgb);
    }

    public byte[] CopyBgrPixels() => BgrPixels.ToArray();

    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Dispose();
}
