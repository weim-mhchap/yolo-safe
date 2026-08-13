using System.Text.Json;
using YoloSafe.App.Models;
using YoloSafe.App.Services;
using YoloSafe.App.ViewModels;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;
using YoloSafe.Core.Services;
using YoloSafe.Core.Strategies;
using YoloSafe.Infrastructure.Alerts;
using YoloSafe.Infrastructure.Inference;
using YoloSafe.Infrastructure.Paths;
using YoloSafe.Infrastructure.Persistence;
using YoloSafe.Infrastructure.Pipeline;
using YoloSafe.Infrastructure.Storage;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.App.Bootstrap;

public sealed record AppRuntime(MainViewModel MainViewModel, ApplicationLifecycle Lifecycle);

/// <summary>Composition root: config -> paths -> schema -> repositories -> fixed models -> services -> view models.</summary>
public sealed class AppBootstrapper
{
    private readonly string _settingsPath;

    public AppBootstrapper(string? settingsPath = null)
    {
        _settingsPath = Path.GetFullPath(settingsPath ?? Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
    }

    public async Task<AppRuntime> InitializeAsync(IUiDispatcher dispatcher, CancellationToken cancellationToken = default)
    {
        var configurationStore = new AppConfigurationStore(_settingsPath);
        var configuration = await configurationStore.LoadAsync(cancellationToken);

        var paths = new AppPaths(configuration.DatabasePath);
        Directory.CreateDirectory(paths.DataDirectory);
        var database = new SqliteDatabase(paths.DatabasePath);
        await new SchemaMigrator(database).MigrateAsync(cancellationToken);

        var alarmRepository = new AlarmRepository(database);
        var configurationRepository = new ConfigurationRepository(database);
        await SaveRuntimeConfigurationAsync(configurationRepository, configuration, cancellationToken);

        var loader = new FixedModelLoader();
        var phoneLoad = await loader.LoadAsync(configuration.ModelRoot, "PersonPhone", cancellationToken);
        var helmetLoad = await loader.LoadAsync(configuration.ModelRoot, "SafetyHelmet", cancellationToken);
        var modelStatuses = new[]
        {
            CreateModelStatus(configuration.ModelRoot, "PersonPhone", phoneLoad),
            CreateModelStatus(configuration.ModelRoot, "SafetyHelmet", helmetLoad)
        };
        var fixedModelsValid = phoneLoad.IsValid && helmetLoad.IsValid;
        var modelStatusText = fixedModelsValid
            ? "双模型文件与 ONNX 契约已校验"
            : string.Join("；", modelStatuses.Where(item => !item.IsValid).Select(item => $"{item.Purpose}: {item.Detail}"));

        var controller = new PipelineController(() => CreatePipeline(
            configuration, paths.DataDirectory, alarmRepository, phoneLoad.Model, helmetLoad.Model, fixedModelsValid),
            new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase)
            {
                ["Phone"] = TimeSpan.FromSeconds(configuration.PhoneTriggerSeconds),
                ["Helmet"] = TimeSpan.FromSeconds(configuration.HelmetTriggerSeconds)
            });
        var retention = new RetentionScheduler(new RetentionService(database, paths.DataDirectory), () => configuration.RetentionDays);
        retention.Start();
        var lifecycle = new ApplicationLifecycle(controller, retention, new DatabaseShutdownStep());

        var live = new LiveMonitorViewModel(
            controller,
            dispatcher,
            fixedModelsValid,
            modelStatusText,
            configuration.HorizontalMirrorEnabled);
        var history = new AlarmHistoryViewModel(
            alarmRepository, dispatcher, paths.DataDirectory, new SnapshotPreviewService());
        var settings = new SettingsViewModel(
            configuration, modelStatuses, configurationStore, new DirectShowCameraDeviceEnumerator());
        return new AppRuntime(new MainViewModel(live, history, settings), lifecycle);
    }

    private static async Task SaveRuntimeConfigurationAsync(
        IConfigurationRepository repository,
        AppConfiguration configuration,
        CancellationToken cancellationToken)
    {
        const string sourceId = "primary";
        var now = DateTimeOffset.UtcNow;
        var address = configuration.SourceType.Equals("Usb", StringComparison.OrdinalIgnoreCase)
            ? configuration.UsbDeviceIndex.ToString()
            : string.IsNullOrWhiteSpace(configuration.SourceAddress) ? "未配置" : configuration.SourceAddress;
        await repository.SaveVideoSourceAsync(new VideoSourceConfiguration(
            sourceId, configuration.SourceName, configuration.SourceType, address, null, true, "{}", now), cancellationToken);

        var phone = ApplyProfile(StrategyProfile.PhoneDefaults(), configuration.PhoneStrategyType,
            configuration.PhoneTriggerSeconds, configuration);
        var helmet = ApplyProfile(StrategyProfile.HelmetDefaults(), configuration.HelmetStrategyType,
            configuration.HelmetTriggerSeconds, configuration);
        await repository.SaveStrategyProfileAsync(phone, now, cancellationToken);
        await repository.SaveStrategyProfileAsync(helmet, now, cancellationToken);

        var zone = configuration.Zones.FirstOrDefault(item => item.Enabled) ?? ConfiguredZone.FullFrame();
        var pointArrays = zone.Points.Select(point => new[] { point.X, point.Y }).ToArray();
        await repository.SaveZoneAsync(new DetectionZoneConfiguration(
            new Guid("31ba0dd6-55dc-4a74-bc36-bfcf0270c677"), sourceId, zone.Name,
            JsonSerializer.Serialize(pointArrays), true, now), cancellationToken);
    }

    private static PipelineFactoryResult CreatePipeline(
        AppConfiguration configuration,
        string dataRoot,
        IAlarmRepository alarmRepository,
        FixedModelDescriptor? phoneDescriptor,
        FixedModelDescriptor? helmetDescriptor,
        bool fixedModelsValid)
    {
        var source = new VideoSourceFactory().Create(CreateVideoOptions(configuration));
        var health = new List<RuntimeHealth>();
        IDetectionModel<RgbImageFrame> phone;
        IDetectionModel<RgbImageFrame> helmet;
        if (!fixedModelsValid || phoneDescriptor is null || helmetDescriptor is null)
        {
            phone = new EmptyDetectionModel("PersonPhone", "missing");
            helmet = new EmptyDetectionModel("SafetyHelmet", "missing");
            health.Add(new RuntimeHealth("Inference", RuntimeHealthState.Degraded,
                "固定双模型不可用：当前连接仅预览，检测与报警未运行。"));
        }
        else
        {
            var inferenceOptions = CreateInferenceOptions(configuration);
            var phoneRuntime = new OnnxDetectionModel(phoneDescriptor, inferenceOptions);
            var helmetRuntime = new OnnxDetectionModel(helmetDescriptor, inferenceOptions);
            if (!phoneRuntime.Health.IsAvailable || !helmetRuntime.Health.IsAvailable)
            {
                var reason = $"PersonPhone: {phoneRuntime.Health.Reason}; SafetyHelmet: {helmetRuntime.Health.Reason}";
                phoneRuntime.Dispose();
                helmetRuntime.Dispose();
                phone = new EmptyDetectionModel("PersonPhone", "runtime-unavailable");
                helmet = new EmptyDetectionModel("SafetyHelmet", "runtime-unavailable");
                health.Add(new RuntimeHealth("Inference", RuntimeHealthState.Degraded,
                    $"推理设备不可用：{reason} 当前连接仅预览。"));
            }
            else
            {
                phone = phoneRuntime;
                helmet = helmetRuntime;
                var fallback = phoneRuntime.Health.IsFallback || helmetRuntime.Health.IsFallback;
                var device = phoneRuntime.Health.Device;
                health.Add(new RuntimeHealth("Inference", fallback ? RuntimeHealthState.Degraded : RuntimeHealthState.Healthy,
                    fallback ? $"Auto/CUDA 初始化失败，已降级到 {device}: {phoneRuntime.Health.Reason}" : $"当前推理设备：{device}"));
            }
        }

        var phoneProfile = ApplyProfile(StrategyProfile.PhoneDefaults(), configuration.PhoneStrategyType,
            configuration.PhoneTriggerSeconds, configuration);
        var helmetProfile = ApplyProfile(StrategyProfile.HelmetDefaults(), configuration.HelmetStrategyType,
            configuration.HelmetTriggerSeconds, configuration);
        var zoneConfiguration = configuration.Zones.FirstOrDefault(item => item.Enabled) ?? ConfiguredZone.FullFrame();
        var polygon = new NormalizedPolygon(zoneConfiguration.Points.Select(point =>
            new NormalizedPoint((float)Math.Clamp(point.X, 0, 1), (float)Math.Clamp(point.Y, 0, 1))));
        var snapshots = new[]
        {
            CreateSnapshot("PersonPhone", phoneDescriptor), CreateSnapshot("SafetyHelmet", helmetDescriptor)
        };
        var alarmSink = configuration.SoundEnabled
            ? (IAlarmSink)new SoundAlarmSink(configuration.AlarmWaveFile)
            : new SilentAlarmSink();
        var pipeline = new DetectionPipeline(source, new LatestFrameBuffer(), phone, helmet,
            new IouObjectTracker(TimeSpan.FromSeconds(2)), new AlarmStateMachine(),
            [new ProximityStrategy(), new HeadCoverageStrategy(), new DisabledStrategy()],
            alarmRepository, new SnapshotStore(dataRoot), alarmSink,
            new DetectionPipelineOptions("primary", polygon, [phoneProfile, helmetProfile], snapshots,
                TimeSpan.FromSeconds(Math.Max(0, configuration.OverlayFreshnessSeconds))));
        return new PipelineFactoryResult(pipeline, health);
    }

    private static VideoSourceOptions CreateVideoOptions(AppConfiguration configuration) =>
        configuration.SourceType.ToLowerInvariant() switch
        {
            "rtsp" => VideoSourceOptions.Rtsp("primary", configuration.SourceAddress),
            "usb" => VideoSourceOptions.Usb("primary", configuration.UsbDeviceIndex),
            _ => VideoSourceOptions.File("primary", ResolveConfiguredPath(configuration.SourceAddress))
        };

    private static string ResolveConfiguredPath(string path) => Path.IsPathRooted(path)
        ? Path.GetFullPath(path)
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));

    private static InferenceOptions CreateInferenceOptions(AppConfiguration configuration) => new()
    {
        Device = Enum.TryParse<InferenceDevice>(configuration.InferenceDevice, true, out var device) ? device : InferenceDevice.Auto,
        AllowCpuFallback = configuration.AllowCpuFallback,
        ConfidenceThreshold = configuration.ConfidenceThreshold,
        NonMaximumSuppressionThreshold = configuration.NmsThreshold,
        MaximumResultAge = TimeSpan.FromSeconds(1)
    };

    private static StrategyProfile ApplyProfile(
        StrategyProfile defaults, string strategyType, double triggerSeconds, AppConfiguration configuration) => defaults with
    {
        StrategyType = strategyType,
        TriggerDuration = TimeSpan.FromSeconds(Math.Max(0, triggerSeconds)),
        MissTolerance = TimeSpan.FromSeconds(Math.Max(0, configuration.MissToleranceSeconds)),
        Cooldown = TimeSpan.FromSeconds(Math.Max(0, configuration.CooldownSeconds))
    };

    private static FixedModelStatus CreateModelStatus(string modelRoot, string purpose, FixedModelLoadResult result)
    {
        var path = Path.Combine(FixedModelLoader.ResolveModelRoot(modelRoot), purpose);
        return result.Model is null
            ? new FixedModelStatus(purpose, false, path, null, null,
                string.Join("; ", result.Errors.Select(item => $"{item.Code}: {item.Message}")))
            : new FixedModelStatus(purpose, true, path, result.Model.Manifest.Version,
                result.Model.Manifest.Sha256, $"{result.Model.Manifest.Name} / {result.Model.Manifest.ValidationStatus}");
    }

    private static PipelineModelSnapshot CreateSnapshot(string purpose, FixedModelDescriptor? descriptor) =>
        descriptor is null
            ? new PipelineModelSnapshot(purpose, "不可用", "missing", "missing")
            : new PipelineModelSnapshot(purpose, descriptor.Manifest.Name, descriptor.Manifest.Version, descriptor.Manifest.Sha256);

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
