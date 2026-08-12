using YoloSafe.App.Services;
using YoloSafe.App.ViewModels;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;

namespace YoloSafe.App.Tests.ViewModels;

public sealed class AlarmHistoryViewModelTests
{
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

    private static AlarmEvent CreateAlarm(int value) => new(
        Guid.NewGuid(), "source", value, "Phone", DateTimeOffset.UtcNow.AddSeconds(-value),
        DateTimeOffset.UtcNow.AddSeconds(-value), null, .8f, "{}", "{}", $"Snapshots/{value}.jpg", true);

    private sealed class RecordingAlarmRepository(IReadOnlyList<AlarmEvent> alarms) : IAlarmRepository
    {
        private readonly List<AlarmEvent> _alarms = alarms.ToList();
        public List<AlarmFilter> Filters { get; } = [];
        public (AlarmDisposition, string)? LastDisposition { get; private set; }
        public Task InsertAsync(AlarmEvent alarmEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateEndAsync(Guid eventId, DateTimeOffset endedAt, float maximumConfidence, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<AlarmEvent>> SearchAsync(AlarmFilter filter, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            Filters.Add(filter);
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
}
