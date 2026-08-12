using System.ComponentModel;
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
    private bool _allowClose;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            LogManager.Setup().LoadConfigurationFromFile(Path.Combine(AppContext.BaseDirectory, "NLog.config"));
            _runtime = await new AppBootstrapper().InitializeAsync(new WpfUiDispatcher(Dispatcher));
            var window = new MainWindow { DataContext = _runtime.MainViewModel };
            window.Closing += OnMainWindowClosing;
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

    private async void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || _runtime is null) return;
        e.Cancel = true;
        try
        {
            await _runtime.Lifecycle.ShutdownAsync();
            _allowClose = true;
            if (sender is Window window)
            {
                window.Closing -= OnMainWindowClosing;
                window.Close();
            }
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Ordered shutdown failed.");
            _allowClose = true;
            if (sender is Window window) window.Close();
        }
    }
}
