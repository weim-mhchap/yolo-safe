using System.Globalization;
using Microsoft.Data.Sqlite;
using YoloSafe.Infrastructure.Persistence;

namespace YoloSafe.Infrastructure.Storage;

public sealed record RetentionFailure(Guid EventId, string Reason);

public sealed record RetentionReport(int DeletedAlarms, int DeletedFiles, int MissingFiles, IReadOnlyList<RetentionFailure> Failures);

/// <summary>Deletes eligible alarm rows only after their local snapshot is deleted or already absent.</summary>
public sealed class RetentionService
{
    private readonly SqliteDatabase _database;
    private readonly string _dataRoot;

    public RetentionService(SqliteDatabase database, string dataRoot)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _dataRoot = Path.GetFullPath(dataRoot);
    }

    public async Task<RetentionReport> RunOnceAsync(
        DateTimeOffset now,
        int retentionDays = 90,
        CancellationToken cancellationToken = default)
    {
        if (retentionDays < 1) throw new ArgumentOutOfRangeException(nameof(retentionDays));
        var cutoff = now.ToUniversalTime().AddDays(-retentionDays);
        var candidates = new List<Candidate>();
        await using (var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT EventId, SnapshotRelativePath FROM AlarmEvents WHERE TriggeredAt < $cutoff ORDER BY TriggeredAt;";
            command.Parameters.AddWithValue("$cutoff", cutoff.ToString("O", CultureInfo.InvariantCulture));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                candidates.Add(new Candidate(Guid.Parse(reader.GetString(0)), reader.IsDBNull(1) ? null : reader.GetString(1)));
            }
        }

        var deletable = new List<Guid>();
        var failures = new List<RetentionFailure>();
        var deletedFiles = 0;
        var missingFiles = 0;
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (candidate.RelativePath is null)
            {
                deletable.Add(candidate.EventId);
                continue;
            }

            var fullPath = Path.GetFullPath(Path.Combine(_dataRoot, candidate.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!IsBelowRoot(fullPath))
            {
                failures.Add(new RetentionFailure(candidate.EventId, "Snapshot path is outside the configured data directory."));
                continue;
            }

            try
            {
                var inferencePath = SnapshotPathConvention.GetInferencePath(fullPath);
                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                    deletedFiles++;
                }
                else
                {
                    missingFiles++;
                }
                if (File.Exists(inferencePath))
                {
                    File.Delete(inferencePath);
                    deletedFiles++;
                }
                deletable.Add(candidate.EventId);
            }
            catch (Exception exception)
            {
                failures.Add(new RetentionFailure(candidate.EventId, $"Snapshot deletion failed ({exception.GetType().Name})."));
            }
        }

        if (deletable.Count > 0)
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var names = new string[deletable.Count];
            for (var index = 0; index < deletable.Count; index++)
            {
                names[index] = $"$id{index}";
                command.Parameters.AddWithValue(names[index], deletable[index].ToString("D"));
            }
            command.CommandText = $"DELETE FROM AlarmEvents WHERE EventId IN ({string.Join(",", names)});";
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return new RetentionReport(deletable.Count, deletedFiles, missingFiles, failures.AsReadOnly());
    }

    private bool IsBelowRoot(string path)
    {
        var relative = Path.GetRelativePath(_dataRoot, path);
        return relative != ".." &&
               !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }

    private sealed record Candidate(Guid EventId, string? RelativePath);
}
