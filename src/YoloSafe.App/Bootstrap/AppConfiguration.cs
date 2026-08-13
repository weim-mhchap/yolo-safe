using System.Text.Json;
using System.Text.Json.Serialization;

namespace YoloSafe.App.Bootstrap;

public sealed class AppConfiguration
{
    public string DatabasePath { get; set; } = "Data/yolo-safe.db";
    public string ModelRoot { get; set; } = "Models";
    public string SourceName { get; set; } = "单路监控";
    public string SourceType { get; set; } = "File";
    public string SourceAddress { get; set; } = "Samples/demo.mp4";
    public int UsbDeviceIndex { get; set; }
    public bool HorizontalMirrorEnabled { get; set; }
    public string InferenceDevice { get; set; } = "Auto";
    public bool AllowCpuFallback { get; set; } = true;
    public float ConfidenceThreshold { get; set; } = .5f;
    public float NmsThreshold { get; set; } = .45f;
    public double OverlayFreshnessSeconds { get; set; } = 3;
    public string PhoneStrategyType { get; set; } = "Proximity";
    public double PhoneTriggerSeconds { get; set; } = 2;
    public string HelmetStrategyType { get; set; } = "HeadCoverage";
    public double HelmetTriggerSeconds { get; set; } = 1;
    public double MissToleranceSeconds { get; set; } = .5;
    public double CooldownSeconds { get; set; } = 5;
    public bool SoundEnabled { get; set; } = true;
    public string? AlarmWaveFile { get; set; }
    public int RetentionDays { get; set; } = 90;
    public int DiskWarningMegabytes { get; set; } = 2048;
    public List<ConfiguredZone> Zones { get; set; } = [ConfiguredZone.FullFrame()];

    public static AppConfiguration CreateDefault() => new();
}

public sealed class ConfiguredZone
{
    public string Name { get; set; } = "全画面区域";
    public bool Enabled { get; set; } = true;
    public List<ConfiguredPoint> Points { get; set; } =
    [
        new(0, 0), new(1, 0), new(1, 1), new(0, 1)
    ];

    public static ConfiguredZone FullFrame() => new();
}

public sealed record ConfiguredPoint(double X, double Y);

public sealed class AppConfigurationStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _path;

    public AppConfigurationStore(string path) => _path = Path.GetFullPath(path);

    public async Task<AppConfiguration> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_path)) return AppConfiguration.CreateDefault();
        await using var stream = File.OpenRead(_path);
        return await JsonSerializer.DeserializeAsync<AppConfiguration>(stream, Options, cancellationToken)
            ?? AppConfiguration.CreateDefault();
    }

    public async Task SaveAsync(AppConfiguration configuration, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(_path);
        if (directory is not null) Directory.CreateDirectory(directory);
        await using var stream = File.Create(_path);
        await JsonSerializer.SerializeAsync(stream, configuration, Options, cancellationToken);
    }
}
