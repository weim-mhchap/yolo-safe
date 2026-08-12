using System.Buffers;
using YoloSafe.Core.Geometry;

namespace YoloSafe.Infrastructure.Inference;

public sealed record RgbImageFrame
{
    public RgbImageFrame(int width, int height, ReadOnlyMemory<byte> pixels)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Image dimensions must be positive.");
        }
        if (pixels.Length != checked(width * height * 3))
        {
            throw new ArgumentException("RGB image data must be tightly packed with three bytes per pixel.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public ReadOnlyMemory<byte> Pixels { get; }
}

public readonly record struct LetterboxMap
{
    private LetterboxMap(
        int sourceWidth,
        int sourceHeight,
        int targetWidth,
        int targetHeight,
        float scale,
        float paddingX,
        float paddingY)
    {
        SourceWidth = sourceWidth;
        SourceHeight = sourceHeight;
        TargetWidth = targetWidth;
        TargetHeight = targetHeight;
        Scale = scale;
        PaddingX = paddingX;
        PaddingY = paddingY;
    }

    public int SourceWidth { get; }

    public int SourceHeight { get; }

    public int TargetWidth { get; }

    public int TargetHeight { get; }

    public float Scale { get; }

    public float PaddingX { get; }

    public float PaddingY { get; }

    public static LetterboxMap Create(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || targetWidth <= 0 || targetHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "Source and target dimensions must be positive.");
        }

        var scale = Math.Min((float)targetWidth / sourceWidth, (float)targetHeight / sourceHeight);
        var scaledWidth = sourceWidth * scale;
        var scaledHeight = sourceHeight * scale;
        return new LetterboxMap(
            sourceWidth,
            sourceHeight,
            targetWidth,
            targetHeight,
            scale,
            (targetWidth - scaledWidth) / 2,
            (targetHeight - scaledHeight) / 2);
    }

    public NormalizedRect ToModel(NormalizedRect source)
    {
        var x = ((source.X * SourceWidth * Scale) + PaddingX) / TargetWidth;
        var y = ((source.Y * SourceHeight * Scale) + PaddingY) / TargetHeight;
        var width = source.Width * SourceWidth * Scale / TargetWidth;
        var height = source.Height * SourceHeight * Scale / TargetHeight;
        return new NormalizedRect(x, y, width, height);
    }

    public NormalizedRect ToSource(NormalizedRect model)
    {
        var left = ((model.X * TargetWidth) - PaddingX) / Scale;
        var top = ((model.Y * TargetHeight) - PaddingY) / Scale;
        var right = (((model.X + model.Width) * TargetWidth) - PaddingX) / Scale;
        var bottom = (((model.Y + model.Height) * TargetHeight) - PaddingY) / Scale;
        return FromSourcePixels(left, top, right, bottom);
    }

    internal bool TryToSource(float left, float top, float right, float bottom, out NormalizedRect rectangle)
    {
        left = (left - PaddingX) / Scale;
        top = (top - PaddingY) / Scale;
        right = (right - PaddingX) / Scale;
        bottom = (bottom - PaddingY) / Scale;

        left = Math.Clamp(left, 0, SourceWidth);
        top = Math.Clamp(top, 0, SourceHeight);
        right = Math.Clamp(right, 0, SourceWidth);
        bottom = Math.Clamp(bottom, 0, SourceHeight);
        if (right - left <= float.Epsilon || bottom - top <= float.Epsilon)
        {
            rectangle = default;
            return false;
        }

        rectangle = FromSourcePixels(left, top, right, bottom);
        return true;
    }

    private NormalizedRect FromSourcePixels(float left, float top, float right, float bottom) =>
        CreateClippedNormalizedRect(left, top, right, bottom);

    private NormalizedRect CreateClippedNormalizedRect(float left, float top, float right, float bottom)
    {
        var normalizedLeft = Math.Clamp(left / SourceWidth, 0f, 1f);
        var normalizedTop = Math.Clamp(top / SourceHeight, 0f, 1f);
        var normalizedRight = Math.Clamp(right / SourceWidth, normalizedLeft, 1f);
        var normalizedBottom = Math.Clamp(bottom / SourceHeight, normalizedTop, 1f);
        var width = Math.Clamp(normalizedRight - normalizedLeft, float.Epsilon, 1f - normalizedLeft);
        var height = Math.Clamp(normalizedBottom - normalizedTop, float.Epsilon, 1f - normalizedTop);
        return new NormalizedRect(normalizedLeft, normalizedTop, width, height);
    }
}

public sealed class PreprocessedImage : IDisposable
{
    private IMemoryOwner<float>? _owner;

    internal PreprocessedImage(IMemoryOwner<float> owner, int length, int[] dimensions, LetterboxMap map)
    {
        _owner = owner;
        Tensor = owner.Memory[..length];
        Dimensions = dimensions;
        Map = map;
    }

    public Memory<float> Tensor { get; }

    public IReadOnlyList<int> Dimensions { get; }

    public LetterboxMap Map { get; }

    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Dispose();
}

/// <summary>Produces a pooled contiguous NCHW float tensor from a tightly packed RGB frame.</summary>
public sealed class ImageTensorPreprocessor
{
    private const byte LetterboxFill = 114;

    public PreprocessedImage Preprocess(RgbImageFrame frame, FixedModelInput contract)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(contract);

        var map = LetterboxMap.Create(frame.Width, frame.Height, contract.Width, contract.Height);
        var planeLength = checked(contract.Width * contract.Height);
        var length = checked(planeLength * 3);
        var owner = MemoryPool<float>.Shared.Rent(length);
        var tensor = owner.Memory.Span[..length];

        try
        {
            for (var channel = 0; channel < 3; channel++)
            {
                var normalizedFill = Normalize(LetterboxFill, channel, contract);
                tensor.Slice(channel * planeLength, planeLength).Fill(normalizedFill);
            }

            var source = frame.Pixels.Span;
            var scaledWidth = Math.Max(1, (int)MathF.Round(frame.Width * map.Scale));
            var scaledHeight = Math.Max(1, (int)MathF.Round(frame.Height * map.Scale));
            var left = (int)MathF.Floor(map.PaddingX);
            var top = (int)MathF.Floor(map.PaddingY);
            var reverseChannels = string.Equals(contract.ColorOrder, "BGR", StringComparison.OrdinalIgnoreCase);

            for (var targetY = 0; targetY < scaledHeight; targetY++)
            {
                var sourceY = Math.Min(frame.Height - 1, (int)(targetY / map.Scale));
                for (var targetX = 0; targetX < scaledWidth; targetX++)
                {
                    var sourceX = Math.Min(frame.Width - 1, (int)(targetX / map.Scale));
                    var sourceOffset = ((sourceY * frame.Width) + sourceX) * 3;
                    var targetOffset = ((top + targetY) * contract.Width) + left + targetX;
                    for (var outputChannel = 0; outputChannel < 3; outputChannel++)
                    {
                        var inputChannel = reverseChannels ? 2 - outputChannel : outputChannel;
                        tensor[(outputChannel * planeLength) + targetOffset] =
                            Normalize(source[sourceOffset + inputChannel], outputChannel, contract);
                    }
                }
            }

            return new PreprocessedImage(owner, length, [1, 3, contract.Height, contract.Width], map);
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }

    private static float Normalize(byte value, int channel, FixedModelInput contract) =>
        ((value * contract.Scale) - contract.Mean[channel]) / contract.Std[channel];
}
