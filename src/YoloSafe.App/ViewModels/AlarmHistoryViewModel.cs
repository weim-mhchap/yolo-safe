using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YoloSafe.App.Models;
using YoloSafe.App.Services;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;

namespace YoloSafe.App.ViewModels;

public partial class AlarmHistoryViewModel : ObservableObject
{
    private readonly IAlarmRepository _repository;
    private readonly IUiDispatcher _dispatcher;
    private readonly ISnapshotPreviewService? _snapshotPreviewService;
    private readonly string _dataRoot;
    private bool _hasLoaded;
    [ObservableProperty] private string? selectedVideoSourceId;
    [ObservableProperty] private string? selectedViolationType;
    [ObservableProperty] private AlarmDisposition? selectedDisposition;
    [ObservableProperty] private DateTimeOffset? triggeredFrom;
    [ObservableProperty] private DateTimeOffset? triggeredTo;
    [ObservableProperty] private int currentPage = 1;
    [ObservableProperty] private int pageSize = 20;
    [ObservableProperty] private int totalCount;
    [ObservableProperty] private int totalPages = 1;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private AlarmHistoryRow? selectedAlarm;
    [ObservableProperty] private string disposedBy = Environment.UserName;
    [ObservableProperty] private string statusMessage = "请选择条件后查询";

    public AlarmHistoryViewModel(
        IAlarmRepository repository,
        IUiDispatcher dispatcher,
        string? dataRoot = null,
        ISnapshotPreviewService? snapshotPreviewService = null)
    {
        _repository = repository;
        _dispatcher = dispatcher;
        _dataRoot = dataRoot ?? AppContext.BaseDirectory;
        _snapshotPreviewService = snapshotPreviewService;
    }

    public ObservableCollection<AlarmHistoryRow> Alarms { get; } = [];
    public IReadOnlyList<string> ViolationTypes { get; } = ["Phone", "Helmet"];
    public IReadOnlyList<AlarmDisposition> Dispositions { get; } = Enum.GetValues<AlarmDisposition>();
    public IReadOnlyList<int> PageSizes { get; } = [10, 20, 50, 100];

    [RelayCommand]
    private async Task SearchAsync(CancellationToken cancellationToken)
    {
        CurrentPage = 1;
        await LoadPageAsync(cancellationToken);
    }

    [RelayCommand(CanExecute = nameof(CanNextPage))]
    private async Task NextPageAsync(CancellationToken cancellationToken)
    {
        CurrentPage++;
        await LoadPageAsync(cancellationToken);
    }

    private bool CanNextPage() => !IsBusy && CurrentPage < TotalPages;

    [RelayCommand(CanExecute = nameof(CanPreviousPage))]
    private async Task PreviousPageAsync(CancellationToken cancellationToken)
    {
        CurrentPage--;
        await LoadPageAsync(cancellationToken);
    }

    private bool CanPreviousPage() => !IsBusy && CurrentPage > 1;

    [RelayCommand(CanExecute = nameof(CanDispose))]
    private Task MarkConfirmedAsync(CancellationToken cancellationToken) => SetDispositionAsync(AlarmDisposition.Confirmed, cancellationToken);

    [RelayCommand(CanExecute = nameof(CanDispose))]
    private Task MarkFalsePositiveAsync(CancellationToken cancellationToken) => SetDispositionAsync(AlarmDisposition.FalsePositive, cancellationToken);

    private bool CanDispose() => SelectedAlarm is not null && !string.IsNullOrWhiteSpace(DisposedBy) && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanLocateSnapshot))]
    private void LocateSnapshot()
    {
        var path = SelectedAlarm?.SnapshotFullPath;
        if (path is null) return;
        if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        else StatusMessage = "截图文件不存在";
    }

    private bool CanLocateSnapshot() => SelectedAlarm?.SnapshotFullPath is not null;

    [RelayCommand(CanExecute = nameof(CanPreviewSnapshot))]
    private void PreviewSnapshot()
    {
        var path = SelectedAlarm?.SnapshotFullPath;
        if (path is null || !File.Exists(path))
        {
            StatusMessage = "截图文件不存在。";
            return;
        }
        if (_snapshotPreviewService is null)
        {
            StatusMessage = "截图预览服务不可用。";
            return;
        }

        try
        {
            _snapshotPreviewService.Show(path);
        }
        catch (Exception exception)
        {
            StatusMessage = $"截图预览失败：{exception.Message}";
        }
    }

    private bool CanPreviewSnapshot() => SelectedAlarm?.SnapshotFullPath is not null;

    partial void OnSelectedAlarmChanged(AlarmHistoryRow? value)
    {
        MarkConfirmedCommand.NotifyCanExecuteChanged();
        MarkFalsePositiveCommand.NotifyCanExecuteChanged();
        LocateSnapshotCommand.NotifyCanExecuteChanged();
        PreviewSnapshotCommand.NotifyCanExecuteChanged();
    }

    partial void OnPageSizeChanged(int value)
    {
        if (!_hasLoaded || value <= 0) return;
        CurrentPage = 1;
        _ = ReloadAfterPageSizeChangedAsync();
    }

    partial void OnDisposedByChanged(string value)
    {
        MarkConfirmedCommand.NotifyCanExecuteChanged();
        MarkFalsePositiveCommand.NotifyCanExecuteChanged();
    }

    private async Task SetDispositionAsync(AlarmDisposition disposition, CancellationToken cancellationToken)
    {
        if (SelectedAlarm is null) return;
        await _repository.SetDispositionAsync(SelectedAlarm.EventId, disposition, DisposedBy.Trim(), DateTimeOffset.UtcNow, cancellationToken);
        await LoadPageAsync(cancellationToken);
    }

    private async Task LoadPageAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        RefreshPagingCommands();
        try
        {
            var filter = CreateFilter();
            TotalCount = await _repository.CountAsync(filter, cancellationToken);
            TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
            CurrentPage = Math.Clamp(CurrentPage, 1, TotalPages);
            var rows = await _repository.SearchAsync(filter, CurrentPage, PageSize, cancellationToken);
            _dispatcher.Post(() =>
            {
                Alarms.Clear();
                foreach (var alarm in rows) Alarms.Add(new AlarmHistoryRow(alarm, _dataRoot));
            });
            StatusMessage = $"共 {TotalCount} 条，第 {CurrentPage}/{TotalPages} 页";
            _hasLoaded = true;
        }
        finally
        {
            IsBusy = false;
            RefreshPagingCommands();
        }
    }

    private async Task ReloadAfterPageSizeChangedAsync()
    {
        try
        {
            await LoadPageAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            StatusMessage = $"分页加载失败：{exception.Message}";
        }
    }

    private AlarmFilter CreateFilter() => new(
        string.IsNullOrWhiteSpace(SelectedVideoSourceId) ? null : SelectedVideoSourceId,
        string.IsNullOrWhiteSpace(SelectedViolationType) ? null : SelectedViolationType,
        SelectedDisposition, TriggeredFrom, TriggeredTo);

    private void RefreshPagingCommands()
    {
        NextPageCommand.NotifyCanExecuteChanged();
        PreviousPageCommand.NotifyCanExecuteChanged();
        MarkConfirmedCommand.NotifyCanExecuteChanged();
        MarkFalsePositiveCommand.NotifyCanExecuteChanged();
    }
}
