using System.Collections.Concurrent;
using YoloSafe.Server.Contracts;
using YoloSafe.Server.Services;

namespace YoloSafe.Server.Runtime;

public sealed class CameraRuntimeManager(
    CameraConfigurationService cameraService,
    DetectionRuntimeFactory runtimeFactory,
    JpegFrameEncoder encoder,
    ServerOptions options,
    ILoggerFactory loggerFactory,
    ILogger<CameraRuntimeManager> logger) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<Task<CameraRuntime>>> _runtimes = new(StringComparer.OrdinalIgnoreCase);

    public CameraRuntimeSnapshot GetSnapshot(CameraConfigurationDto camera)
    {
        if (_runtimes.TryGetValue(camera.Id, out var lazy) && lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully)
            return lazy.Value.Result.Snapshot;
        if (!camera.Enabled) return CameraRuntimeSnapshot.Offline("摄像头已停用");
        if (camera.IsDemo) return new CameraRuntimeSnapshot("online", "演示占位画面", 0, 0, 0, 0, 0, Array.Empty<DetectionBoxDto>());
        return CameraRuntimeSnapshot.Offline("等待浏览器建立实时流连接");
    }

    public InferenceQueueSnapshot GetInferenceQueueSnapshot()
    {
        var running = _runtimes.Values
            .Where(lazy => lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully)
            .Select(lazy => lazy.Value.Result.Snapshot)
            .ToArray();
        return new InferenceQueueSnapshot(running.Sum(runtime => runtime.QueueDepth), running.Length);
    }

    public async Task<CameraStreamSubscription> SubscribeAsync(string cameraId, CancellationToken cancellationToken)
    {
        var camera = await cameraService.GetAsync(cameraId, cancellationToken)
            ?? throw new KeyNotFoundException($"Camera '{cameraId}' was not found.");
        if (!camera.Enabled) throw new InvalidOperationException("Camera is disabled.");
        if (camera.IsDemo) throw new InvalidOperationException("Demo camera has no physical media source.");
        if (!_runtimes.ContainsKey(cameraId) && _runtimes.Count >= Math.Clamp(options.MaximumConcurrentCameras, 1, 64))
            throw new InvalidOperationException("The maximum number of concurrent camera runtimes has been reached.");

        var lazy = _runtimes.GetOrAdd(cameraId, _ => new Lazy<Task<CameraRuntime>>(
            () => CreateRuntimeAsync(camera, CancellationToken.None), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            var runtime = await lazy.Value.WaitAsync(cancellationToken);
            return await runtime.SubscribeAsync(cancellationToken);
        }
        catch
        {
            _runtimes.TryRemove(new KeyValuePair<string, Lazy<Task<CameraRuntime>>>(cameraId, lazy));
            if (lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully) await lazy.Value.Result.DisposeAsync();
            throw;
        }
    }

    public async Task InvalidateAsync(string cameraId)
    {
        if (!_runtimes.TryRemove(cameraId, out var lazy) || !lazy.IsValueCreated) return;
        try { await (await lazy.Value).DisposeAsync(); }
        catch (Exception exception) { logger.LogWarning(exception, "Camera runtime invalidation failed CameraId={CameraId}", cameraId); }
    }

    public async ValueTask DisposeAsync()
    {
        var runtimes = _runtimes.ToArray();
        _runtimes.Clear();
        foreach (var pair in runtimes)
        {
            if (!pair.Value.IsValueCreated) continue;
            try { await (await pair.Value.Value).DisposeAsync(); }
            catch (Exception exception) { logger.LogWarning(exception, "Camera runtime shutdown failed CameraId={CameraId}", pair.Key); }
        }
    }

    private async Task<CameraRuntime> CreateRuntimeAsync(CameraConfigurationDto camera, CancellationToken cancellationToken)
    {
        logger.LogInformation("Creating camera runtime CameraId={CameraId} SourceType={SourceType} DeviceIndex={DeviceIndex}",
            camera.Id, camera.SourceType, camera.DeviceIndex);
        var parts = await runtimeFactory.CreateAsync(camera, cancellationToken);
        return new CameraRuntime(camera, parts, encoder, options,
            loggerFactory.CreateLogger<CameraRuntime>(), OnRuntimeIdleAsync);
    }

    private async Task OnRuntimeIdleAsync(CameraRuntime runtime)
    {
        if (!_runtimes.TryGetValue(runtime.CameraId, out var lazy) || !lazy.IsValueCreated ||
            !lazy.Value.IsCompletedSuccessfully || !ReferenceEquals(lazy.Value.Result, runtime)) return;
        if (!_runtimes.TryRemove(new KeyValuePair<string, Lazy<Task<CameraRuntime>>>(runtime.CameraId, lazy))) return;
        logger.LogInformation("Stopping idle camera runtime CameraId={CameraId}", runtime.CameraId);
        await runtime.DisposeAsync();
    }
}

public sealed record InferenceQueueSnapshot(int Depth, int Capacity);
