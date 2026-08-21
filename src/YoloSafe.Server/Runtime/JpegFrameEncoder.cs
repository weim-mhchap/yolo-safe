using System.Runtime.InteropServices;
using OpenCvSharp;
using YoloSafe.Infrastructure.Pipeline;

namespace YoloSafe.Server.Runtime;

public sealed class JpegFrameEncoder(ServerOptions options)
{
    private readonly int _quality = Math.Clamp(options.JpegQuality, 30, 95);

    public byte[] Encode(PreviewFrame frame)
    {
        using var image = new Mat(frame.Height, frame.Width, MatType.CV_8UC3);
        var pixels = frame.BgrPixels.ToArray();
        Marshal.Copy(pixels, 0, image.Data, pixels.Length);
        Cv2.ImEncode(".jpg", image, out var encoded, [new ImageEncodingParam(ImwriteFlags.JpegQuality, _quality)]);
        if (encoded.Length == 0)
            throw new InvalidOperationException("OpenCV could not encode the preview frame as JPEG.");
        return encoded;
    }
}
