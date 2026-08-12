using YoloSafe.App.Bootstrap;
using YoloSafe.App.Services;

namespace YoloSafe.App.Tests.Bootstrap;

public sealed class AppBootstrapperTests
{
    [Fact]
    public async Task InitializeAsync_MigratesSchemaAndStartsUiWhenFixedModelsAreMissing()
    {
        var runtime = await new AppBootstrapper().InitializeAsync(new ImmediateUiDispatcher());
        try
        {
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Data", "yolo-safe.db")));
            Assert.False(runtime.MainViewModel.LiveMonitor.IsDetectionAvailable);
            Assert.True(runtime.MainViewModel.LiveMonitor.ConnectCommand.CanExecute(null));
            Assert.Equal(2, runtime.MainViewModel.Settings.Models.Count);
            Assert.All(runtime.MainViewModel.Settings.Models, status => Assert.False(status.IsValid));
        }
        finally
        {
            await runtime.Lifecycle.ShutdownAsync();
        }
    }
}
