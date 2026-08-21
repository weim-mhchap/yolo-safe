using System.Diagnostics;
using System.Windows;
using NLog;
using YoloSafe.App.Bootstrap;
using YoloSafe.App.Services;
using YoloSafe.App.Views;

namespace YoloSafe.App;

public partial class App : Application
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private AppRuntime? _runtime;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            LogManager.Setup().LoadConfigurationFromFile(Path.Combine(AppContext.BaseDirectory, "NLog.config"));
            _runtime = await new AppBootstrapper().InitializeAsync(new WpfUiDispatcher(Dispatcher));
            var window = new MainWindow(
                () => _runtime.Lifecycle.ShutdownAsync(),
                RestartCurrentProcess)
            {
                DataContext = _runtime.MainViewModel
            };
            MainWindow = window;
            window.Show();
        }
        catch (Exception exception)
        {
            Logger.Fatal(exception, "Application startup failed.");
            MessageBox.Show($"YOLO Safe 启动失败：{exception.Message}", "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private static void RestartCurrentProcess()
    {
        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new InvalidOperationException("无法确定当前程序的可执行文件路径。");
        }
        // 启动一个新的进程来运行当前应用程序的可执行文件
        Process.Start(new ProcessStartInfo(executablePath)
        {
            UseShellExecute = true,
            WorkingDirectory = AppContext.BaseDirectory
        });
    }

}
