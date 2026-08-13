using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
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
    private Task? _shutdownTask;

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

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        // MainWindow's confirmation handler runs first. Respect a user cancellation.
        if (e.Cancel || _allowClose || _runtime is null || sender is not Window window) return;

        e.Cancel = true;
        _shutdownTask ??= ShutdownAndCloseAsync(window);
    }

    private async Task ShutdownAndCloseAsync(Window window)
    {
        try
        {
            await _runtime!.Lifecycle.ShutdownAsync();
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Ordered shutdown failed.");
        }

        // Even when ShutdownAsync completes synchronously, never call Close from the active
        // Closing event stack. Queue the final close after WPF finishes the cancelled close.
        await window.Dispatcher.InvokeAsync(() =>
        {
            _allowClose = true;
            window.Closing -= OnMainWindowClosing;
            window.Close();
        }, DispatcherPriority.ApplicationIdle);
    }
}
