using YoloSafe.App.Services;
using YoloSafe.App.ViewModels;

namespace YoloSafe.App.Tests.ViewModels;

public sealed class LiveMonitorViewModelTests
{
    [Fact]
    public async Task ConnectCommand_PreventsDuplicateStarts_AndDispatcherOwnsUpdates()
    {
        var controller = new FakePipelineController();
        var dispatcher = new RecordingDispatcher();
        var viewModel = new LiveMonitorViewModel(controller, dispatcher, true, "模型已就绪");

        var first = viewModel.ConnectCommand.ExecuteAsync(null);
        await controller.StartEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(viewModel.ConnectCommand.CanExecute(null));
        viewModel.ConnectCommand.Execute(null);
        controller.ReleaseStart.SetResult();
        await first;

        controller.RaiseHealth(new RuntimeHealth("Video", RuntimeHealthState.Healthy, "视频流正常"));
        Assert.Equal(1, controller.StartCalls);
        Assert.True(dispatcher.InvocationCount > 0);
        Assert.Equal("视频流正常", viewModel.VideoStatus);
    }

    [Fact]
    public void MissingModels_DisablesDetectionButKeepsPreviewConnectionAvailable()
    {
        var viewModel = new LiveMonitorViewModel(
            new FakePipelineController(), new RecordingDispatcher(), false, "缺少 PersonPhone 模型");

        Assert.True(viewModel.ConnectCommand.CanExecute(null));
        Assert.False(viewModel.IsDetectionAvailable);
        Assert.Contains("缺少", viewModel.PersistentError);
    }

    [Fact]
    public void PreviewBurst_QueuesOneUiUpdateAndRendersLatestFrame()
    {
        var controller = new FakePipelineController();
        var dispatcher = new QueuedDispatcher();
        var viewModel = new LiveMonitorViewModel(controller, dispatcher, true, "ready");

        controller.RaisePreview(new PreviewData(1, DateTimeOffset.UtcNow, 1, 1, new byte[] { 1, 2, 3 }));
        controller.RaisePreview(new PreviewData(2, DateTimeOffset.UtcNow, 1, 1, new byte[] { 4, 5, 6 }));
        controller.RaisePreview(new PreviewData(3, DateTimeOffset.UtcNow, 1, 1, new byte[] { 7, 8, 9 }));

        Assert.Single(dispatcher.Pending);
        dispatcher.RunNext();
        var pixels = new byte[3];
        ((System.Windows.Media.Imaging.BitmapSource)viewModel.PreviewImage!).CopyPixels(pixels, 3, 0);
        Assert.Equal(new byte[] { 7, 8, 9 }, pixels);
    }

    [Fact]
    public void HorizontalMirror_ChangesLivePreviewScaleAndCanBeRestored()
    {
        var viewModel = new LiveMonitorViewModel(
            new FakePipelineController(), new RecordingDispatcher(), true, "模型已就绪");

        Assert.Equal(1, viewModel.PreviewScaleX);

        viewModel.IsHorizontallyMirrored = true;
        Assert.Equal(-1, viewModel.PreviewScaleX);

        viewModel.IsHorizontallyMirrored = false;
        Assert.Equal(1, viewModel.PreviewScaleX);
    }

    [Fact]
    public async Task DisconnectCommand_YieldsWhilePotentiallyBlockingNativeStopRuns()
    {
        var controller = new FakePipelineController();
        var viewModel = new LiveMonitorViewModel(controller, new RecordingDispatcher(), true, "模型已就绪");

        var connect = viewModel.ConnectCommand.ExecuteAsync(null);
        await controller.StartEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        controller.ReleaseStart.SetResult();
        await connect;

        var invocation = Task.Factory.StartNew(
            () => viewModel.DisconnectCommand.ExecuteAsync(null),
            CancellationToken.None,
            TaskCreationOptions.DenyChildAttach,
            TaskScheduler.Default);
        await controller.StopEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Task commandTask;
        try
        {
            commandTask = await invocation.WaitAsync(TimeSpan.FromMilliseconds(250));
        }
        finally
        {
            controller.ReleaseStop.Set();
        }
        await commandTask;

        Assert.Equal("已断开", viewModel.VideoStatus);
    }

    private sealed class RecordingDispatcher : IUiDispatcher
    {
        public int InvocationCount { get; private set; }
        public void Post(Action action) { InvocationCount++; action(); }
    }

    private sealed class QueuedDispatcher : IUiDispatcher
    {
        public Queue<Action> Pending { get; } = new();
        public void Post(Action action) => Pending.Enqueue(action);
        public void RunNext() => Pending.Dequeue()();
    }

    private sealed class FakePipelineController : IPipelineController
    {
        public event Action<PreviewData>? PreviewAvailable;
        public event Action<OverlayData>? OverlayAvailable { add { } remove { } }
        public event Action<AlarmData>? AlarmRaised { add { } remove { } }
        public event Action<RuntimeHealth>? HealthChanged;
        public event Action<RuntimeMetrics>? MetricsChanged { add { } remove { } }
        public int StartCalls { get; private set; }
        public TaskCompletionSource StartEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseStart { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource StopEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim ReleaseStop { get; } = new(false);
        public async Task StartAsync(CancellationToken cancellationToken = default)
        {
            StartCalls++;
            StartEntered.TrySetResult();
            await ReleaseStart.Task.WaitAsync(cancellationToken);
        }
        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            StopEntered.TrySetResult();
            ReleaseStop.Wait(cancellationToken); // Represents a native OpenCV/ONNX cleanup call that cannot yield.
            return Task.CompletedTask;
        }
        public void RaiseHealth(RuntimeHealth health) => HealthChanged?.Invoke(health);
        public void RaisePreview(PreviewData preview) => PreviewAvailable?.Invoke(preview);
    }
}
