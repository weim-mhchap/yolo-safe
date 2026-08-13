using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using NLog;
using YoloSafe.App.ViewModels;

namespace YoloSafe.App.Views;

public partial class MainWindow : Window
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly Func<Task>? _shutdownAsync;
    private readonly Action? _restartApplication;
    private bool _exitConfirmed;
    private bool _allowClose;
    private bool _restartAfterShutdown;
    private bool _settingsEventsAttached;
    private Task? _shutdownTask;

    public MainWindow() : this(null, null)
    {
    }

    public MainWindow(Func<Task>? shutdownAsync, Action? restartApplication)
    {
        _shutdownAsync = shutdownAsync;
        _restartApplication = restartApplication;
        InitializeComponent();
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_settingsEventsAttached || DataContext is not MainViewModel viewModel) return;

        viewModel.Settings.SettingsSaved += OnSettingsSaved;
        _settingsEventsAttached = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_settingsEventsAttached && DataContext is MainViewModel viewModel)
        {
            viewModel.Settings.SettingsSaved -= OnSettingsSaved;
        }
        base.OnClosed(e);
    }

    private void OnSettingsSaved(object? sender, EventArgs e)
    {
        if (_shutdownTask is not null) return;

        var restartNow = StyledMessageDialog.Confirm(
            "配置保存成功",
            "系统配置已保存，重启程序后生效。\n是否立即重启程序？",
            "立即重启",
            "稍后重启");
        if (!restartNow) return;

        _exitConfirmed = true;
        _restartAfterShutdown = true;
        IsEnabled = false;
        _shutdownTask = ShutdownAndCloseAsync();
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
            if (_restartAfterShutdown)
            {
                try
                {
                    _restartApplication?.Invoke();
                }
                catch (Exception exception)
                {
                    Logger.Error(exception, "Application restart failed.");
                    StyledMessageDialog.Show(
                        "重启失败",
                        $"无法自动重启程序：{exception.Message}\n请手动重新打开程序。",
                        StyledMessageKind.Error);
                }
            }

            _allowClose = true;
            Close();
        }, DispatcherPriority.ApplicationIdle);
    }
}
