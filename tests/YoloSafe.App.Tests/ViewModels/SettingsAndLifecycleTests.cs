using YoloSafe.App.Bootstrap;
using YoloSafe.App.Models;
using YoloSafe.App.Services;
using YoloSafe.App.ViewModels;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.App.Tests.ViewModels;

public sealed class SettingsAndLifecycleTests
{
    [Fact]
    public void CameraDevice_UsesFriendlyNameForComboBoxDisplay()
    {
        var camera = new CameraDeviceInfo(1, "Logitech Webcam C930e");

        Assert.Equal("Logitech Webcam C930e", camera.DisplayName);
        Assert.Equal("Logitech Webcam C930e", camera.ToString());
    }

    [Fact]
    public void ZoneEditor_NormalizesAndClampsPixelCoordinates()
    {
        var viewModel = new ZoneEditorViewModel();
        viewModel.SetCanvasSize(1920, 1080);
        viewModel.AddPoint(-10, 270);
        viewModel.AddPoint(960, 540);
        viewModel.AddPoint(2000, 1200);

        Assert.Equal(new[] { new ZonePoint(0, .25), new ZonePoint(.5, .5), new ZonePoint(1, 1) }, viewModel.Points);
        Assert.True(viewModel.IsValid);
    }

    [Fact]
    public async Task CameraList_IsDetectedAtStartup_AndRefreshUpdatesSelectedDeviceIndex()
    {
        var configuration = AppConfiguration.CreateDefault();
        configuration.UsbDeviceIndex = 1;
        var enumerator = new SequenceCameraEnumerator(
            [new CameraDeviceInfo(0, "Integrated Camera"), new CameraDeviceInfo(1, "USB Camera")],
            [new CameraDeviceInfo(0, "USB Camera")]);

        var viewModel = new SettingsViewModel(configuration, [], cameraDeviceEnumerator: enumerator);

        Assert.Equal("USB Camera", viewModel.SelectedCamera?.Name);
        Assert.Equal(1, viewModel.UsbDeviceIndex);

        await viewModel.RefreshCamerasCommand.ExecuteAsync(null);

        Assert.Single(viewModel.Cameras);
        Assert.Equal("USB Camera", viewModel.SelectedCamera?.Name);
        Assert.Equal(0, viewModel.UsbDeviceIndex);
    }

    [Fact]
    public void SettingsExposeSourceStrategyThresholdSoundAndRuntimeDevice()
    {
        var configuration = AppConfiguration.CreateDefault();
        var models = new[]
        {
            new FixedModelStatus("PersonPhone", false, "Models/PersonPhone", null, null, "目录缺失"),
            new FixedModelStatus("SafetyHelmet", true, "Models/SafetyHelmet", "helmet-v1", "abc", "已校验")
        };

        var viewModel = new SettingsViewModel(configuration, models);

        Assert.Equal(new[] { "Rtsp", "Usb", "File" }, viewModel.SourceTypes);
        Assert.Contains("Proximity", viewModel.PhoneStrategyTypes);
        Assert.Contains("Disabled", viewModel.PhoneStrategyTypes);
        Assert.Equal(2, viewModel.PhoneTriggerSeconds);
        Assert.True(viewModel.SoundEnabled);
        Assert.Equal(new[] { "Auto", "Cuda", "Cpu" }, viewModel.InferenceDevices);
        Assert.All(viewModel.Models, model => Assert.True(model.IsReadOnly));
    }

    [Fact]
    public async Task SuccessfulSave_RaisesRestartPromptRequest_ButInvalidSettingsDoNot()
    {
        var viewModel = new SettingsViewModel(AppConfiguration.CreateDefault(), []);
        var savedCount = 0;
        viewModel.SettingsSaved += (_, _) => savedCount++;

        viewModel.RetentionDays = 0;
        await viewModel.SaveCommand.ExecuteAsync(null);
        Assert.Equal(0, savedCount);

        viewModel.RetentionDays = 90;
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(1, savedCount);
        Assert.Contains("重启", viewModel.SaveStatus);
    }

    [Fact]
    public async Task Save_PersistsHorizontalMirrorSetting()
    {
        var directory = Path.Combine(Path.GetTempPath(), "yolo-safe-settings-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "appsettings.json");
        var store = new AppConfigurationStore(path);
        var viewModel = new SettingsViewModel(AppConfiguration.CreateDefault(), [], store);

        try
        {
            viewModel.HorizontalMirrorEnabled = true;
            await viewModel.SaveCommand.ExecuteAsync(null);

            var saved = await store.LoadAsync();
            Assert.True(saved.HorizontalMirrorEnabled);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ShutdownStopsPipelineThenRetentionThenDatabase()
    {
        var calls = new List<string>();
        var lifecycle = new ApplicationLifecycle(
            new DelegateShutdownStep("pipeline", calls),
            new DelegateShutdownStep("retention", calls),
            new DelegateShutdownStep("database", calls));

        await lifecycle.ShutdownAsync();

        Assert.Equal(new[] { "pipeline", "retention", "database" }, calls);
    }

    [Fact]
    public async Task ShutdownStillReleasesRetentionAndDatabaseWhenPipelineStopFails()
    {
        var calls = new List<string>();
        var lifecycle = new ApplicationLifecycle(
            new DelegateShutdownStep("pipeline", calls, true),
            new DelegateShutdownStep("retention", calls),
            new DelegateShutdownStep("database", calls));

        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.ShutdownAsync());

        Assert.Equal(new[] { "pipeline", "retention", "database" }, calls);
    }

    private sealed class DelegateShutdownStep(string name, List<string> calls, bool fail = false) : IShutdownStep
    {
        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            calls.Add(name);
            if (fail) throw new InvalidOperationException(name);
            return Task.CompletedTask;
        }
    }

    private sealed class SequenceCameraEnumerator(params IReadOnlyList<CameraDeviceInfo>[] results) : ICameraDeviceEnumerator
    {
        private readonly Queue<IReadOnlyList<CameraDeviceInfo>> _results = new(results);

        public IReadOnlyList<CameraDeviceInfo> Enumerate() =>
            _results.Count > 0 ? _results.Dequeue() : [];
    }
}
