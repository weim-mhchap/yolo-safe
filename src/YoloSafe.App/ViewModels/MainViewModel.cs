using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace YoloSafe.App.ViewModels;

public partial class MainViewModel(
    LiveMonitorViewModel liveMonitor,
    AlarmHistoryViewModel alarmHistory,
    SettingsViewModel settings) : ObservableObject
{
    [ObservableProperty] private int selectedPage;
    public LiveMonitorViewModel LiveMonitor { get; } = liveMonitor;
    public AlarmHistoryViewModel AlarmHistory { get; } = alarmHistory;
    public SettingsViewModel Settings { get; } = settings;
    public string CurrentTime => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

    [RelayCommand] private void Navigate(string? page) => SelectedPage = page switch
    {
        "History" => 1,
        "Settings" => 2,
        _ => 0
    };
}
