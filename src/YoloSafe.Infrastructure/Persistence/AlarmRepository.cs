using System.Globalization;
using Microsoft.Data.Sqlite;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;

namespace YoloSafe.Infrastructure.Persistence;

public sealed class AlarmRepository : IAlarmRepository
{
    private readonly SqliteDatabase _database;

    public AlarmRepository(SqliteDatabase database) => _database = database ?? throw new ArgumentNullException(nameof(database));

    public async Task<AlarmEvent?> GetAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EventId, VideoSourceId, TrackId, ViolationType, FirstSeenAt, TriggeredAt, EndedAt, MaximumConfidence, StrategyProfileSnapshot, ModelManifestSnapshot, SnapshotRelativePath, EvidenceSaved, Disposition, DispositionBy, DisposedAt FROM AlarmEvents WHERE EventId = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", eventId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? MapAlarm(reader) : null;
    }

    public async Task InsertAsync(AlarmEvent alarmEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(alarmEvent);
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"INSERT INTO AlarmEvents (
EventId, VideoSourceId, TrackId, ViolationType, FirstSeenAt, TriggeredAt, EndedAt, MaximumConfidence,
StrategyProfileSnapshot, ModelManifestSnapshot, SnapshotRelativePath, EvidenceSaved, Disposition, DispositionBy, DisposedAt)
VALUES ($id, $source, $track, $type, $first, $triggered, $ended, $maximum, $strategy, $model, $snapshot, $evidence, $disposition, $by, $disposed);";
        AddAlarmParameters(command, alarmEvent);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateEndAsync(Guid eventId, DateTimeOffset endedAt, float maximumConfidence, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE AlarmEvents SET EndedAt = $ended, MaximumConfidence = MAX(MaximumConfidence, $maximum) WHERE EventId = $id;";
        command.Parameters.AddWithValue("$ended", StoreTime(endedAt));
        command.Parameters.AddWithValue("$maximum", maximumConfidence);
        command.Parameters.AddWithValue("$id", eventId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AlarmEvent>> SearchAsync(AlarmFilter filter, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ValidatePage(page, pageSize);
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EventId, VideoSourceId, TrackId, ViolationType, FirstSeenAt, TriggeredAt, EndedAt, MaximumConfidence, StrategyProfileSnapshot, ModelManifestSnapshot, SnapshotRelativePath, EvidenceSaved, Disposition, DispositionBy, DisposedAt FROM AlarmEvents";
        AppendFilter(command, filter);
        command.CommandText += " ORDER BY TriggeredAt DESC, EventId DESC LIMIT $limit OFFSET $offset;";
        command.Parameters.AddWithValue("$limit", pageSize);
        command.Parameters.AddWithValue("$offset", checked((page - 1) * pageSize));

        var events = new List<AlarmEvent>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            events.Add(MapAlarm(reader));
        }

        return events.AsReadOnly();
    }

    public async Task<int> CountAsync(AlarmFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM AlarmEvents";
        AppendFilter(command, filter);
        command.CommandText += ";";
        return checked(Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture));
    }

    public async Task SetDispositionAsync(Guid eventId, AlarmDisposition disposition, string disposedBy, DateTimeOffset disposedAt, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(disposedBy);
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using var current = connection.CreateCommand();
        current.Transaction = transaction;
        current.CommandText = "SELECT Disposition FROM AlarmEvents WHERE EventId = $id;";
        current.Parameters.AddWithValue("$id", eventId.ToString("D"));
        var oldValue = await current.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (oldValue is null)
        {
            throw new KeyNotFoundException($"Alarm event '{eventId}' was not found.");
        }

        await using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE AlarmEvents SET Disposition = $disposition, DispositionBy = $by, DisposedAt = $disposed WHERE EventId = $id;";
        update.Parameters.AddWithValue("$disposition", (int)disposition);
        update.Parameters.AddWithValue("$by", disposedBy);
        update.Parameters.AddWithValue("$disposed", StoreTime(disposedAt));
        update.Parameters.AddWithValue("$id", eventId.ToString("D"));
        await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await ConfigurationRepository.InsertAuditAsync(connection, transaction, $"alarm.{eventId:D}.disposition", ((AlarmDisposition)Convert.ToInt32(oldValue, CultureInfo.InvariantCulture)).ToString(), disposition.ToString(), disposedBy, disposedAt, sensitive: false, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void AppendFilter(SqliteCommand command, AlarmFilter filter)
    {
        var predicates = new List<string>();
        if (!string.IsNullOrWhiteSpace(filter.VideoSourceId))
        {
            predicates.Add("VideoSourceId = $source");
            command.Parameters.AddWithValue("$source", filter.VideoSourceId);
        }

        if (!string.IsNullOrWhiteSpace(filter.ViolationType))
        {
            predicates.Add("ViolationType = $type");
            command.Parameters.AddWithValue("$type", filter.ViolationType);
        }

        if (filter.Disposition is { } disposition)
        {
            predicates.Add("Disposition = $disposition");
            command.Parameters.AddWithValue("$disposition", (int)disposition);
        }

        if (filter.TriggeredFrom is { } from)
        {
            predicates.Add("TriggeredAt >= $from");
            command.Parameters.AddWithValue("$from", StoreTime(from));
        }

        if (filter.TriggeredTo is { } to)
        {
            predicates.Add("TriggeredAt <= $to");
            command.Parameters.AddWithValue("$to", StoreTime(to));
        }

        if (predicates.Count > 0)
        {
            command.CommandText += " WHERE " + string.Join(" AND ", predicates);
        }
    }

    private static void AddAlarmParameters(SqliteCommand command, AlarmEvent alarmEvent)
    {
        command.Parameters.AddWithValue("$id", alarmEvent.EventId.ToString("D"));
        command.Parameters.AddWithValue("$source", alarmEvent.VideoSourceId);
        command.Parameters.AddWithValue("$track", alarmEvent.TrackId);
        command.Parameters.AddWithValue("$type", alarmEvent.ViolationType);
        command.Parameters.AddWithValue("$first", StoreTime(alarmEvent.FirstSeenAt));
        command.Parameters.AddWithValue("$triggered", StoreTime(alarmEvent.TriggeredAt));
        command.Parameters.AddWithValue("$ended", (object?)alarmEvent.EndedAt is null ? DBNull.Value : StoreTime(alarmEvent.EndedAt.Value));
        command.Parameters.AddWithValue("$maximum", alarmEvent.MaximumConfidence);
        command.Parameters.AddWithValue("$strategy", alarmEvent.StrategyProfileSnapshot);
        command.Parameters.AddWithValue("$model", alarmEvent.ModelManifestSnapshot);
        command.Parameters.AddWithValue("$snapshot", (object?)alarmEvent.SnapshotRelativePath ?? DBNull.Value);
        command.Parameters.AddWithValue("$evidence", alarmEvent.EvidenceSaved ? 1 : 0);
        command.Parameters.AddWithValue("$disposition", (int)alarmEvent.Disposition);
        command.Parameters.AddWithValue("$by", (object?)alarmEvent.DispositionBy ?? DBNull.Value);
        command.Parameters.AddWithValue("$disposed", alarmEvent.DisposedAt is null ? DBNull.Value : StoreTime(alarmEvent.DisposedAt.Value));
    }

    private static AlarmEvent MapAlarm(SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetInt32(2), reader.GetString(3),
        ReadTime(reader.GetString(4)), ReadTime(reader.GetString(5)), reader.IsDBNull(6) ? null : ReadTime(reader.GetString(6)),
        reader.GetFloat(7), reader.GetString(8), reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetString(10),
        reader.GetInt64(11) != 0, (AlarmDisposition)reader.GetInt32(12), reader.IsDBNull(13) ? null : reader.GetString(13),
        reader.IsDBNull(14) ? null : ReadTime(reader.GetString(14)));

    private static string StoreTime(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ReadTime(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static void ValidatePage(int page, int pageSize)
    {
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page));
        if (pageSize < 1) throw new ArgumentOutOfRangeException(nameof(pageSize));
    }
}
