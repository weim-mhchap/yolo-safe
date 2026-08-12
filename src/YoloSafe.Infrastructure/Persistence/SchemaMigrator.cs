using Microsoft.Data.Sqlite;

namespace YoloSafe.Infrastructure.Persistence;

/// <summary>Applies versioned schema changes before repositories are used.</summary>
public sealed class SchemaMigrator
{
    private const int InitialSchemaVersion = 1;
    private const int ModelValidationStatusSchemaVersion = 2;
    private const int RecoverableModelImportSchemaVersion = 3;
    private readonly SqliteDatabase _database;

    public SchemaMigrator(SqliteDatabase database) => _database = database ?? throw new ArgumentNullException(nameof(database));

    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        var schemaVersionsAlreadyExists = await TableExistsAsync(connection, "SchemaVersions", cancellationToken).ConfigureAwait(false);

        if (!schemaVersionsAlreadyExists)
        {
            await using var wal = connection.CreateCommand();
            wal.CommandText = "PRAGMA journal_mode = WAL;";
            await wal.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var versionTable = connection.CreateCommand();
        versionTable.CommandText = "CREATE TABLE IF NOT EXISTS SchemaVersions (Version INTEGER NOT NULL PRIMARY KEY, AppliedAt TEXT NOT NULL);";
        await versionTable.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        if (!await IsVersionAppliedAsync(connection, InitialSchemaVersion, cancellationToken).ConfigureAwait(false))
        {
            await ApplyInitialSchemaAsync(connection, cancellationToken).ConfigureAwait(false);
        }

        if (!await IsVersionAppliedAsync(connection, ModelValidationStatusSchemaVersion, cancellationToken).ConfigureAwait(false))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, "ALTER TABLE ModelPackages ADD COLUMN ValidationStatus TEXT NOT NULL DEFAULT 'BaselineOnly';", cancellationToken).ConfigureAwait(false);
            await RecordVersionAsync(connection, transaction, ModelValidationStatusSchemaVersion, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!await IsVersionAppliedAsync(connection, RecoverableModelImportSchemaVersion, cancellationToken).ConfigureAwait(false))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, @"
ALTER TABLE ModelPackages ADD COLUMN ManifestJson TEXT NOT NULL DEFAULT '{}';
ALTER TABLE ModelPackages ADD COLUMN ImportState TEXT NOT NULL DEFAULT 'Ready';
CREATE TABLE ModelActivationHistory (
    Sequence INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
    Purpose TEXT NOT NULL,
    PreviousPackageId TEXT NULL,
    NewPackageId TEXT NOT NULL,
    Action TEXT NOT NULL,
    ChangedBy TEXT NOT NULL,
    ChangedAt TEXT NOT NULL,
    FOREIGN KEY (PreviousPackageId) REFERENCES ModelPackages(PackageId),
    FOREIGN KEY (NewPackageId) REFERENCES ModelPackages(PackageId));
CREATE INDEX IX_ModelActivationHistory_PurposeSequence ON ModelActivationHistory(Purpose, Sequence DESC);", cancellationToken).ConfigureAwait(false);
            await RecordVersionAsync(connection, transaction, RecoverableModelImportSchemaVersion, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

    }

    private static async Task ApplyInitialSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, @"
CREATE TABLE IF NOT EXISTS VideoSources (
    VideoSourceId TEXT NOT NULL PRIMARY KEY, Name TEXT NOT NULL, SourceType TEXT NOT NULL,
    Address TEXT NOT NULL, EncryptedCredential TEXT NULL, Enabled INTEGER NOT NULL,
    ReconnectOptionsJson TEXT NOT NULL, UpdatedAt TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS DetectionZones (
    ZoneId TEXT NOT NULL PRIMARY KEY, VideoSourceId TEXT NOT NULL, Name TEXT NOT NULL,
    NormalizedPolygonJson TEXT NOT NULL, Enabled INTEGER NOT NULL, UpdatedAt TEXT NOT NULL,
    FOREIGN KEY (VideoSourceId) REFERENCES VideoSources(VideoSourceId) ON DELETE CASCADE);
CREATE TABLE IF NOT EXISTS StrategyProfiles (
    ViolationType TEXT NOT NULL PRIMARY KEY, StrategyType TEXT NOT NULL, ConfigurationJson TEXT NOT NULL,
    Enabled INTEGER NOT NULL, UpdatedAt TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS ModelPackages (
    PackageId TEXT NOT NULL PRIMARY KEY, Purpose TEXT NOT NULL, Name TEXT NOT NULL, Version TEXT NOT NULL,
    OnnxRelativePath TEXT NOT NULL, LabelsJson TEXT NOT NULL, Sha256 TEXT NOT NULL, License TEXT NOT NULL,
    Source TEXT NOT NULL, IsActive INTEGER NOT NULL, UpdatedAt TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS AlarmEvents (
    EventId TEXT NOT NULL PRIMARY KEY, VideoSourceId TEXT NOT NULL, TrackId INTEGER NOT NULL,
    ViolationType TEXT NOT NULL, FirstSeenAt TEXT NOT NULL, TriggeredAt TEXT NOT NULL, EndedAt TEXT NULL,
    MaximumConfidence REAL NOT NULL, StrategyProfileSnapshot TEXT NOT NULL, ModelManifestSnapshot TEXT NOT NULL,
    SnapshotRelativePath TEXT NULL, EvidenceSaved INTEGER NOT NULL, Disposition INTEGER NOT NULL,
    DispositionBy TEXT NULL, DisposedAt TEXT NULL,
    FOREIGN KEY (VideoSourceId) REFERENCES VideoSources(VideoSourceId));
CREATE TABLE IF NOT EXISTS ConfigurationChanges (
    ChangeId TEXT NOT NULL PRIMARY KEY, ConfigurationKey TEXT NOT NULL, OldValue TEXT NULL, NewValue TEXT NULL,
    ChangedBy TEXT NOT NULL, ChangedAt TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS IX_AlarmEvents_TriggeredAt ON AlarmEvents(TriggeredAt DESC);
CREATE INDEX IF NOT EXISTS IX_AlarmEvents_Source ON AlarmEvents(VideoSourceId);
CREATE INDEX IF NOT EXISTS IX_AlarmEvents_Type ON AlarmEvents(ViolationType);
CREATE INDEX IF NOT EXISTS IX_AlarmEvents_Disposition ON AlarmEvents(Disposition);
CREATE INDEX IF NOT EXISTS IX_DetectionZones_Source ON DetectionZones(VideoSourceId);
CREATE UNIQUE INDEX IF NOT EXISTS UX_ModelPackages_ActivePurpose ON ModelPackages(Purpose) WHERE IsActive = 1;", cancellationToken).ConfigureAwait(false);

        await RecordVersionAsync(connection, transaction, InitialSchemaVersion, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string tableName, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1;";
        command.Parameters.AddWithValue("$name", tableName);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    private static async Task<bool> IsVersionAppliedAsync(SqliteConnection connection, int version, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM SchemaVersions WHERE Version = $version LIMIT 1;";
        command.Parameters.AddWithValue("$version", version);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task RecordVersionAsync(SqliteConnection connection, SqliteTransaction transaction, int schemaVersion, CancellationToken cancellationToken)
    {
        await using var version = connection.CreateCommand();
        version.Transaction = transaction;
        version.CommandText = "INSERT INTO SchemaVersions (Version, AppliedAt) VALUES ($version, $appliedAt);";
        version.Parameters.AddWithValue("$version", schemaVersion);
        version.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O"));
        await version.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
