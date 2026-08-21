using YoloSafe.App.Services;
using YoloSafe.App.ViewModels;
using YoloSafe.App.Models;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;

namespace YoloSafe.App.Tests.ViewModels;

public sealed class AlarmHistoryViewModelTests
{
    [Fact]
    public void AlarmPresentation_ConvertsStoredUtcTimeToComputerLocalTime()
    {
        var utc = new DateTimeOffset(2026, 8, 12, 6, 30, 0, TimeSpan.Zero);
        var china = TimeZoneInfo.CreateCustomTimeZone("UTC+08", TimeSpan.FromHours(8), "UTC+08", "UTC+08");
        var alarmEvent = CreateAlarm(1) with { TriggeredAt = utc };

        Assert.Equal(
            new DateTimeOffset(2026, 8, 12, 14, 30, 0, TimeSpan.FromHours(8)),
            AlarmDisplayTime.ToLocal(utc, china));
    }

    [Fact]
    public async Task FiltersAndPagingUseOneSnapshot_AndDispositionRefreshesCurrentPage()
    {
        var repository = new RecordingAlarmRepository(Enumerable.Range(1, 23).Select(CreateAlarm).ToArray());
        var viewModel = new AlarmHistoryViewModel(repository, new ImmediateUiDispatcher()) { PageSize = 10 };
        viewModel.SelectedViolationType = "Phone";

        await viewModel.SearchCommand.ExecuteAsync(null);
        await viewModel.NextPageCommand.ExecuteAsync(null);
        viewModel.SelectedAlarm = viewModel.Alarms[0];
        viewModel.DisposedBy = "operator";
        await viewModel.MarkConfirmedCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.CurrentPage);
        Assert.Equal(3, viewModel.TotalPages);
        Assert.All(repository.Filters, filter => Assert.Equal("Phone", filter.ViolationType));
        Assert.Equal((AlarmDisposition.Confirmed, "operator"), repository.LastDisposition);
        Assert.Contains(viewModel.Alarms, alarm => alarm.Disposition == AlarmDisposition.Confirmed);
    }

    [Fact]
    public async Task ChangingPageSize_AfterSearch_ReloadsFirstPageWithSelectedSize()
    {
        var repository = new RecordingAlarmRepository(Enumerable.Range(1, 23).Select(CreateAlarm).ToArray());
        var viewModel = new AlarmHistoryViewModel(repository, new ImmediateUiDispatcher());
        await viewModel.SearchCommand.ExecuteAsync(null);
        await viewModel.NextPageCommand.ExecuteAsync(null);

        viewModel.PageSize = 10;
        await repository.PageSizeChanged.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, viewModel.CurrentPage);
        Assert.Equal(10, repository.LastPageSize);
        Assert.Equal(3, viewModel.TotalPages);
    }

    [Fact]
    public async Task PreviewSnapshot_WithExistingEvidence_UsesInAppPreviewService()
    {
        var dataRoot = Path.Combine(Path.GetTempPath(), $"yolo-safe-preview-{Guid.NewGuid():N}");
        var snapshot = Path.Combine(dataRoot, "Snapshots", "1.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(snapshot)!);
        await File.WriteAllBytesAsync(snapshot, [0xFF, 0xD8, 0xFF, 0xD9]);
        try
        {
            var preview = new RecordingSnapshotPreviewService();
            var repository = new RecordingAlarmRepository([CreateAlarm(1)]);
            var viewModel = new AlarmHistoryViewModel(repository, new ImmediateUiDispatcher(), dataRoot, preview);
            await viewModel.SearchCommand.ExecuteAsync(null);
            viewModel.SelectedAlarm = Assert.Single(viewModel.Alarms);

            viewModel.PreviewSnapshotCommand.Execute(null);

            Assert.Equal(Path.GetFullPath(snapshot), preview.LastPath);
        }
        finally
        {
            Directory.Delete(dataRoot, true);
        }
    }

    private static AlarmEvent CreateAlarm(int value) => new(
        Guid.NewGuid(), "source", value, "Phone", DateTimeOffset.UtcNow.AddSeconds(-value),
        DateTimeOffset.UtcNow.AddSeconds(-value), null, .8f, "{}", "{}", $"Snapshots/{value}.jpg", true);

    private sealed class RecordingAlarmRepository(IReadOnlyList<AlarmEvent> alarms) : IAlarmRepository
    {
        public Task<AlarmEvent?> GetAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(alarms.FirstOrDefault(alarm => alarm.EventId == eventId));

        private readonly List<AlarmEvent> _alarms = alarms.ToList();
        public List<AlarmFilter> Filters { get; } = [];
        public (AlarmDisposition, string)? LastDisposition { get; private set; }
        public int LastPageSize { get; private set; }
        public TaskCompletionSource PageSizeChanged { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task InsertAsync(AlarmEvent alarmEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateEndAsync(Guid eventId, DateTimeOffset endedAt, float maximumConfidence, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<AlarmEvent>> SearchAsync(AlarmFilter filter, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            Filters.Add(filter);
            LastPageSize = pageSize;
            if (pageSize == 10) PageSizeChanged.TrySetResult();
            return Task.FromResult<IReadOnlyList<AlarmEvent>>(_alarms.Skip((page - 1) * pageSize).Take(pageSize).ToArray());
        }
        public Task<int> CountAsync(AlarmFilter filter, CancellationToken cancellationToken = default)
        {
            Filters.Add(filter);
            return Task.FromResult(_alarms.Count);
        }
        public Task SetDispositionAsync(Guid eventId, AlarmDisposition disposition, string disposedBy, DateTimeOffset disposedAt, CancellationToken cancellationToken = default)
        {
            LastDisposition = (disposition, disposedBy);
            var index = _alarms.FindIndex(item => item.EventId == eventId);
            _alarms[index] = _alarms[index] with { Disposition = disposition, DispositionBy = disposedBy, DisposedAt = disposedAt };
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingSnapshotPreviewService : ISnapshotPreviewService
    {
        public string? LastPath { get; private set; }

        public void Show(string imagePath) => LastPath = imagePath;
    }
}
