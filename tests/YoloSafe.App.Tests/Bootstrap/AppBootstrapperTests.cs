using YoloSafe.App.Bootstrap;
using YoloSafe.App.Services;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace YoloSafe.App.Tests.Bootstrap;

public sealed class AppBootstrapperTests
{
    [Fact]
    public async Task InitializeAsync_MigratesSchemaAndStartsUiWhenFixedModelsAreMissing()
    {
        var root = Path.Combine(Path.GetTempPath(), "yolo-safe-bootstrap-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var databasePath = Path.Combine(root, "Data", "yolo-safe.db");
        var settingsPath = Path.Combine(root, "appsettings.json");
        await File.WriteAllTextAsync(settingsPath, JsonSerializer.Serialize(new AppConfiguration
        {
            DatabasePath = databasePath,
            ModelRoot = Path.Combine(root, "Models"),
            HorizontalMirrorEnabled = true
        }));

        var runtime = await new AppBootstrapper(settingsPath).InitializeAsync(new ImmediateUiDispatcher());
        try
        {
            Assert.True(File.Exists(databasePath));
            Assert.False(runtime.MainViewModel.LiveMonitor.IsDetectionAvailable);
            Assert.True(runtime.MainViewModel.LiveMonitor.ConnectCommand.CanExecute(null));
            Assert.True(runtime.MainViewModel.LiveMonitor.IsHorizontallyMirrored);
            Assert.Equal(2, runtime.MainViewModel.Settings.Models.Count);
            Assert.All(runtime.MainViewModel.Settings.Models, status => Assert.False(status.IsValid));
        }
        finally
        {
            await runtime.Lifecycle.ShutdownAsync();
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }
}
