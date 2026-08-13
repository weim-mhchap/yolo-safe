using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using NLog;

namespace YoloSafe.App.Views;

public partial class MainWindow : Window
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly Func<Task>? _shutdownAsync;
    private bool _exitConfirmed;
    private bool _allowClose;
    private Task? _shutdownTask;

    public MainWindow() : this(null)
    {
    }

    public MainWindow(Func<Task>? shutdownAsync)
    {
        _shutdownAsync = shutdownAsync;
        InitializeComponent();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;

        if (!_exitConfirmed)
        {
            var shouldExit = StyledMessageDialog.Confirm(
                "退出程序",
                "确定要退出 YOLO Safe 工业安全监控吗？\n退出后将停止实时监控和检测任务。");
            if (!shouldExit)
            {
                e.Cancel = true;
                return;
            }

            _exitConfirmed = true;
        }

        if (_shutdownAsync is null) return;

        e.Cancel = true;
        _shutdownTask ??= ShutdownAndCloseAsync();
    }

    private async Task ShutdownAndCloseAsync()
    {
        try
        {
            await _shutdownAsync!();
        }
        catch (Exception exception)
        {
            Logger.Error(exception, "Ordered shutdown failed.");
        }

        // Always leave the current Closing event before starting the final close.
        await Dispatcher.InvokeAsync(() =>
        {
            _allowClose = true;
            Close();
        }, DispatcherPriority.ApplicationIdle);
    }
}
