using Microsoft.Data.Sqlite;

namespace YoloSafe.Infrastructure.Persistence;

/// <summary>Applies versioned schema changes before repositories are used.</summary>
public sealed class SchemaMigrator
{
    private const int InitialSchemaVersion = 1;
    private const int DetectionZoneStrategiesVersion = 2;
    private const int DetectionZoneAppearanceVersion = 3;
    private const int AuthenticationVersion = 4;
    private const int RoleManagementVersion = 5;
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

            await using var version = connection.CreateCommand();
            version.Transaction = transaction;
            version.CommandText = "INSERT INTO SchemaVersions (Version, AppliedAt) VALUES ($version, $appliedAt);";
            version.Parameters.AddWithValue("$version", InitialSchemaVersion);
            version.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O"));
            await version.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!await IsVersionAppliedAsync(connection, DetectionZoneStrategiesVersion, cancellationToken).ConfigureAwait(false))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction,
                "ALTER TABLE DetectionZones ADD COLUMN StrategyTypesJson TEXT NOT NULL DEFAULT '[\"Phone\",\"Helmet\"]';",
                cancellationToken).ConfigureAwait(false);
            await using var version = connection.CreateCommand();
            version.Transaction = transaction;
            version.CommandText = "INSERT INTO SchemaVersions (Version, AppliedAt) VALUES ($version, $appliedAt);";
            version.Parameters.AddWithValue("$version", DetectionZoneStrategiesVersion);
            version.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O"));
            await version.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!await IsVersionAppliedAsync(connection, DetectionZoneAppearanceVersion, cancellationToken).ConfigureAwait(false))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, @"
ALTER TABLE DetectionZones ADD COLUMN StrokeColor TEXT NOT NULL DEFAULT '#32D6F4';
ALTER TABLE DetectionZones ADD COLUMN StrokeStyle TEXT NOT NULL DEFAULT 'Dashed';", cancellationToken).ConfigureAwait(false);
            await using var version = connection.CreateCommand();
            version.Transaction = transaction;
            version.CommandText = "INSERT INTO SchemaVersions (Version, AppliedAt) VALUES ($version, $appliedAt);";
            version.Parameters.AddWithValue("$version", DetectionZoneAppearanceVersion);
            version.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O"));
            await version.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!await IsVersionAppliedAsync(connection, AuthenticationVersion, cancellationToken).ConfigureAwait(false))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, @"
CREATE TABLE IF NOT EXISTS Users (
    UserId TEXT NOT NULL PRIMARY KEY,
    Username TEXT NOT NULL COLLATE NOCASE UNIQUE,
    DisplayName TEXT NOT NULL,
    PasswordHash TEXT NOT NULL,
    Role TEXT NOT NULL,
    Enabled INTEGER NOT NULL,
    FailedAttempts INTEGER NOT NULL DEFAULT 0,
    LockedUntil TEXT NULL,
    LastLoginAt TEXT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS IX_Users_Username ON Users(Username);", cancellationToken).ConfigureAwait(false);
            await using var version = connection.CreateCommand();
            version.Transaction = transaction;
            version.CommandText = "INSERT INTO SchemaVersions (Version, AppliedAt) VALUES ($version, $appliedAt);";
            version.Parameters.AddWithValue("$version", AuthenticationVersion);
            version.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O"));
            await version.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!await IsVersionAppliedAsync(connection, RoleManagementVersion, cancellationToken).ConfigureAwait(false))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, transaction, @"
CREATE TABLE IF NOT EXISTS Roles (
    RoleKey TEXT NOT NULL PRIMARY KEY,
    Name TEXT NOT NULL,
    Description TEXT NOT NULL,
    IsSystem INTEGER NOT NULL,
    PermissionsJson TEXT NOT NULL,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL);", cancellationToken).ConfigureAwait(false);
            await using var version = connection.CreateCommand();
            version.Transaction = transaction;
            version.CommandText = "INSERT INTO SchemaVersions (Version, AppliedAt) VALUES ($version, $appliedAt);";
            version.Parameters.AddWithValue("$version", RoleManagementVersion);
            version.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O"));
            await version.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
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
}
