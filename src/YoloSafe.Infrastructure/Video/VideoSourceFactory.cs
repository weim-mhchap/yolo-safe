namespace YoloSafe.Infrastructure.Video;

public sealed class VideoSourceFactory
{
    private readonly IVideoCaptureFactory _captureFactory;

    public VideoSourceFactory(IVideoCaptureFactory? captureFactory = null) =>
        _captureFactory = captureFactory ?? new OpenCvVideoCaptureFactory();

    public IVideoSource Create(VideoSourceOptions options, ReconnectPolicy? reconnectPolicy = null) =>
        new OpenCvVideoSource(options, _captureFactory, reconnectPolicy);
}
