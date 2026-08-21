using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;
using YoloSafe.Core.Services;
using YoloSafe.Core.Strategies;
using YoloSafe.Infrastructure.Alerts;
using YoloSafe.Infrastructure.Inference;
using YoloSafe.Infrastructure.Pipeline;
using YoloSafe.Infrastructure.Storage;
using YoloSafe.Infrastructure.Video;
using YoloSafe.Server.Contracts;
using System.Text.Json;

namespace YoloSafe.Server.Runtime;

public sealed record DetectionRuntimeParts(DetectionPipeline Pipeline, string ModelStatus);

public sealed class DetectionRuntimeFactory(
    ServerOptions options,
    IHostEnvironment environment,
    IConfigurationRepository configurationRepository,
    IAlarmRepository alarmRepository,
    ILogger<DetectionRuntimeFactory> logger)
{
    private readonly SemaphoreSlim _modelGate = new(1, 1);
    private ModelSet? _models;

    public async Task<DetectionRuntimeParts> CreateAsync(CameraConfigurationDto camera, CancellationToken cancellationToken)
    {
        var modelSet = await GetModelsAsync(cancellationToken);
        var sourceOptions = camera.SourceType.Equals("usb", StringComparison.OrdinalIgnoreCase)
            ? VideoSourceOptions.Usb(camera.Id, camera.DeviceIndex ?? throw new InvalidOperationException("USB camera has no device index."))
            : VideoSourceOptions.Rtsp(camera.Id, camera.PrimaryUrl);
        var source = new VideoSourceFactory().Create(sourceOptions);

        IDetectionModel<RgbImageFrame> phoneModel;
        IDetectionModel<RgbImageFrame> helmetModel;
        var modelStatus = "preview-only";
        if (modelSet.Phone is not null && modelSet.Helmet is not null)
        {
            var inferenceOptions = new InferenceOptions
            {
                Device = InferenceDevice.Auto,
                AllowCpuFallback = true,
                ConfidenceThreshold = .5f,
                NonMaximumSuppressionThreshold = .45f,
                MaximumResultAge = TimeSpan.FromSeconds(1)
            };
            var phone = new OnnxDetectionModel(modelSet.Phone, inferenceOptions);
            var helmet = new OnnxDetectionModel(modelSet.Helmet, inferenceOptions);
            if (phone.Health.IsAvailable && helmet.Health.IsAvailable)
            {
                phoneModel = phone;
                helmetModel = helmet;
                modelStatus = $"{phone.Health.Device}/{helmet.Health.Device}";
            }
            else
            {
                logger.LogWarning("Inference unavailable for camera {CameraId}; PersonPhone={PhoneReason}; SafetyHelmet={HelmetReason}",
                    camera.Id, phone.Health.Reason, helmet.Health.Reason);
                phone.Dispose();
                helmet.Dispose();
                phoneModel = new EmptyDetectionModel("PersonPhone", "unavailable");
                helmetModel = new EmptyDetectionModel("SafetyHelmet", "unavailable");
            }
        }
        else
        {
            phoneModel = new EmptyDetectionModel("PersonPhone", "missing");
            helmetModel = new EmptyDetectionModel("SafetyHelmet", "missing");
        }

        var profiles = await configurationRepository.GetStrategyProfilesAsync(cancellationToken);
        if (profiles.Count == 0) profiles = [StrategyProfile.PhoneDefaults(), StrategyProfile.HelmetDefaults()];
        var storedZones = await configurationRepository.GetZonesAsync(camera.Id, cancellationToken);
        IReadOnlyList<PipelineDetectionZone>? runtimeZones = storedZones.Count == 0 ? null : storedZones
            .Where(zone => zone.Enabled)
            .Select(MapZone)
            .ToArray();
        var fullFrame = new NormalizedPolygon([
            new NormalizedPoint(0, 0), new NormalizedPoint(1, 0),
            new NormalizedPoint(1, 1), new NormalizedPoint(0, 1)]);
        var snapshots = new[]
        {
            Snapshot("PersonPhone", modelSet.Phone), Snapshot("SafetyHelmet", modelSet.Helmet)
        };
        var dataRoot = Path.Combine(environment.ContentRootPath, "Data");
        var pipeline = new DetectionPipeline(
            source,
            new LatestFrameBuffer(),
            phoneModel,
            helmetModel,
            new IouObjectTracker(TimeSpan.FromSeconds(2)),
            new AlarmStateMachine(),
            [new ProximityStrategy(), new HeadCoverageStrategy(), new DisabledStrategy()],
            alarmRepository,
            new SnapshotStore(dataRoot),
            new SilentAlarmSink(),
            new DetectionPipelineOptions(camera.Id, fullFrame, profiles, snapshots, TimeSpan.FromSeconds(1), runtimeZones));
        return new DetectionRuntimeParts(pipeline, modelStatus);
    }

    private async Task<ModelSet> GetModelsAsync(CancellationToken cancellationToken)
    {
        if (_models is not null) return _models;
        await _modelGate.WaitAsync(cancellationToken);
        try
        {
            if (_models is not null) return _models;
            var root = Path.GetFullPath(Path.IsPathRooted(options.ModelRoot)
                ? options.ModelRoot
                : Path.Combine(environment.ContentRootPath, options.ModelRoot));
            var loader = new FixedModelLoader();
            var phone = await loader.LoadAsync(root, "PersonPhone", cancellationToken);
            var helmet = await loader.LoadAsync(root, "SafetyHelmet", cancellationToken);
            LogModelResult("PersonPhone", phone);
            LogModelResult("SafetyHelmet", helmet);
            _models = new ModelSet(phone.Model, helmet.Model);
            return _models;
        }
        finally { _modelGate.Release(); }
    }

    private void LogModelResult(string purpose, FixedModelLoadResult result)
    {
        if (result.Model is null)
            logger.LogError("Model validation failed for {Purpose}: {Errors}", purpose,
                string.Join(';', result.Errors.Select(error => error.Code)));
        else
            logger.LogInformation("Model {Purpose} loaded: {Name} {Version} SHA256={Sha256Prefix}",
                purpose, result.Model.Manifest.Name, result.Model.Manifest.Version, result.Model.Manifest.Sha256[..12]);
    }

    private static PipelineModelSnapshot Snapshot(string purpose, FixedModelDescriptor? model) => model is null
        ? new PipelineModelSnapshot(purpose, "unavailable", "missing", "missing")
        : new PipelineModelSnapshot(purpose, model.Manifest.Name, model.Manifest.Version, model.Manifest.Sha256);

    private static PipelineDetectionZone MapZone(DetectionZoneConfiguration zone)
    {
        var points = JsonSerializer.Deserialize<float[][]>(zone.NormalizedPolygonJson)
            ?? throw new InvalidDataException($"Detection zone '{zone.ZoneId}' has no points.");
        var strategies = JsonSerializer.Deserialize<string[]>(zone.StrategyTypesJson) ?? [];
        return new PipelineDetectionZone(zone.Name,
            new NormalizedPolygon(points.Select(point => new NormalizedPoint(point[0], point[1]))),
            new HashSet<string>(strategies, StringComparer.OrdinalIgnoreCase));
    }

    private sealed record ModelSet(FixedModelDescriptor? Phone, FixedModelDescriptor? Helmet);

    private sealed class EmptyDetectionModel(string purpose, string version) : IDetectionModel<RgbImageFrame>
    {
        public string Purpose { get; } = purpose;
        public string Version { get; } = version;
        public ValueTask<IReadOnlyList<Detection>> DetectAsync(RgbImageFrame frame, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<Detection>>(Array.Empty<Detection>());
    }

    private sealed class SilentAlarmSink : IAlarmSink
    {
        public ValueTask PublishAsync(PipelineAlarm alarm, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}
