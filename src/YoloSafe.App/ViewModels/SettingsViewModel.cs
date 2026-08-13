using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YoloSafe.App.Bootstrap;
using YoloSafe.App.Models;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly AppConfiguration _configuration;
    private readonly AppConfigurationStore? _store;
    private readonly ICameraDeviceEnumerator _cameraDeviceEnumerator;
    [ObservableProperty] private string sourceName;
    [ObservableProperty] private string sourceType;
    [ObservableProperty] private string sourceAddress;
    [ObservableProperty] private int usbDeviceIndex;
    [ObservableProperty] private bool horizontalMirrorEnabled;
    [ObservableProperty] private CameraDeviceInfo? selectedCamera;
    [ObservableProperty] private string cameraStatus = string.Empty;
    [ObservableProperty] private string inferenceDevice;
    [ObservableProperty] private bool allowCpuFallback;
    [ObservableProperty] private double confidenceThreshold;
    [ObservableProperty] private string phoneStrategyType;
    [ObservableProperty] private double phoneTriggerSeconds;
    [ObservableProperty] private string helmetStrategyType;
    [ObservableProperty] private double helmetTriggerSeconds;
    [ObservableProperty] private double missToleranceSeconds;
    [ObservableProperty] private double cooldownSeconds;
    [ObservableProperty] private bool soundEnabled;
    [ObservableProperty] private int retentionDays;
    [ObservableProperty] private int diskWarningMegabytes;
    [ObservableProperty] private string saveStatus = "设置修改后点击保存；连接期间的修改下次连接生效";

    public event EventHandler? SettingsSaved;

    public SettingsViewModel(
        AppConfiguration configuration,
        IEnumerable<FixedModelStatus> models,
        AppConfigurationStore? store = null,
        ICameraDeviceEnumerator? cameraDeviceEnumerator = null)
    {
        _configuration = configuration;
        _store = store;
        _cameraDeviceEnumerator = cameraDeviceEnumerator ?? new EmptyCameraDeviceEnumerator();
        SourceName = configuration.SourceName;
        SourceType = configuration.SourceType;
        SourceAddress = configuration.SourceAddress;
        UsbDeviceIndex = configuration.UsbDeviceIndex;
        HorizontalMirrorEnabled = configuration.HorizontalMirrorEnabled;
        InferenceDevice = configuration.InferenceDevice;
        AllowCpuFallback = configuration.AllowCpuFallback;
        ConfidenceThreshold = configuration.ConfidenceThreshold;
        PhoneStrategyType = configuration.PhoneStrategyType;
        PhoneTriggerSeconds = configuration.PhoneTriggerSeconds;
        HelmetStrategyType = configuration.HelmetStrategyType;
        HelmetTriggerSeconds = configuration.HelmetTriggerSeconds;
        MissToleranceSeconds = configuration.MissToleranceSeconds;
        CooldownSeconds = configuration.CooldownSeconds;
        SoundEnabled = configuration.SoundEnabled;
        RetentionDays = configuration.RetentionDays;
        DiskWarningMegabytes = configuration.DiskWarningMegabytes;
        Models = new ObservableCollection<FixedModelStatus>(models);
        RefreshCameraList();
        var zone = configuration.Zones.FirstOrDefault(item => item.Enabled) ?? ConfiguredZone.FullFrame();
        ZoneEditor.ZoneName = zone.Name;
        ZoneEditor.Enabled = zone.Enabled;
        ZoneEditor.LoadNormalized(zone.Points.Select(point => new ZonePoint(point.X, point.Y)));
    }

    public IReadOnlyList<string> SourceTypes { get; } = ["Rtsp", "Usb", "File"];
    public IReadOnlyList<string> InferenceDevices { get; } = ["Auto", "Cuda", "Cpu"];
    public IReadOnlyList<string> PhoneStrategyTypes { get; } = ["Proximity", "Disabled"];
    public IReadOnlyList<string> HelmetStrategyTypes { get; } = ["HeadCoverage", "Disabled"];
    public ObservableCollection<FixedModelStatus> Models { get; }
    public ObservableCollection<CameraDeviceInfo> Cameras { get; } = [];
    public ZoneEditorViewModel ZoneEditor { get; } = new();

    [RelayCommand]
    private async Task RefreshCamerasAsync()
    {
        CameraStatus = "正在识别摄像头…";
        var devices = await Task.Run(_cameraDeviceEnumerator.Enumerate);
        ApplyCameraList(devices);
    }

    partial void OnSelectedCameraChanged(CameraDeviceInfo? value)
    {
        if (value is not null) UsbDeviceIndex = value.Index;
    }

    private void RefreshCameraList() => ApplyCameraList(_cameraDeviceEnumerator.Enumerate());

    private void ApplyCameraList(IReadOnlyList<CameraDeviceInfo> devices)
    {
        Cameras.Clear();
        foreach (var device in devices) Cameras.Add(device);

        SelectedCamera = Cameras.FirstOrDefault(device => device.Index == UsbDeviceIndex);
        if (SelectedCamera is null && Cameras.Count > 0)
        {
            SelectedCamera = Cameras[0];
        }

        if (Cameras.Count == 0)
        {
            var configured = new CameraDeviceInfo(UsbDeviceIndex, "未检测到摄像头，保留当前配置");
            Cameras.Add(configured);
            SelectedCamera = configured;
            CameraStatus = "未检测到可用摄像头，请检查连接和Windows相机权限。";
        }
        else
        {
            CameraStatus = $"已识别 {devices.Count} 个摄像头。";
        }
    }

    [RelayCommand]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (PhoneTriggerSeconds < 0 || HelmetTriggerSeconds < 0 || MissToleranceSeconds < 0 || CooldownSeconds < 0)
        {
            SaveStatus = "持续时间、漏检容忍和冷却时间不能小于 0";
            return;
        }
        if (RetentionDays < 1)
        {
            SaveStatus = "保留天数至少为 1 天";
            return;
        }

        _configuration.SourceName = SourceName.Trim();
        _configuration.SourceType = SourceType;
        _configuration.SourceAddress = SourceAddress.Trim();
        _configuration.UsbDeviceIndex = UsbDeviceIndex;
        _configuration.HorizontalMirrorEnabled = HorizontalMirrorEnabled;
        _configuration.InferenceDevice = InferenceDevice;
        _configuration.AllowCpuFallback = AllowCpuFallback;
        _configuration.ConfidenceThreshold = (float)Math.Clamp(ConfidenceThreshold, 0, 1);
        _configuration.PhoneStrategyType = PhoneStrategyType;
        _configuration.PhoneTriggerSeconds = PhoneTriggerSeconds;
        _configuration.HelmetStrategyType = HelmetStrategyType;
        _configuration.HelmetTriggerSeconds = HelmetTriggerSeconds;
        _configuration.MissToleranceSeconds = MissToleranceSeconds;
        _configuration.CooldownSeconds = CooldownSeconds;
        _configuration.SoundEnabled = SoundEnabled;
        _configuration.RetentionDays = RetentionDays;
        _configuration.DiskWarningMegabytes = DiskWarningMegabytes;
        if (ZoneEditor.IsValid)
        {
            _configuration.Zones =
            [
                new ConfiguredZone
                {
                    Name = ZoneEditor.ZoneName,
                    Enabled = ZoneEditor.Enabled,
                    Points = ZoneEditor.Points.Select(point => new ConfiguredPoint(point.X, point.Y)).ToList()
                }
            ];
        }
        if (_store is not null) await _store.SaveAsync(_configuration, cancellationToken);
        SaveStatus = "设置已保存；重启程序后生效";
        SettingsSaved?.Invoke(this, EventArgs.Empty);
    }
}
