using YoloSafe.Core.Models;

namespace YoloSafe.Core.Abstractions;

public interface IAlarmRepository
{
    Task<AlarmEvent?> GetAsync(Guid eventId, CancellationToken cancellationToken = default);

    Task InsertAsync(AlarmEvent alarmEvent, CancellationToken cancellationToken = default);

    Task UpdateEndAsync(Guid eventId, DateTimeOffset endedAt, float maximumConfidence, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AlarmEvent>> SearchAsync(AlarmFilter filter, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<int> CountAsync(AlarmFilter filter, CancellationToken cancellationToken = default);

    Task SetDispositionAsync(Guid eventId, AlarmDisposition disposition, string disposedBy, DateTimeOffset disposedAt, CancellationToken cancellationToken = default);
}
