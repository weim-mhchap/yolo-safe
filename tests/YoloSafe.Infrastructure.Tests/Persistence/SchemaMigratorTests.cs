using Microsoft.Data.Sqlite;
using Xunit;
using YoloSafe.Infrastructure.Paths;
using YoloSafe.Infrastructure.Persistence;

namespace YoloSafe.Infrastructure.Tests.Persistence;

public sealed class SchemaMigratorTests
{
    [Fact]
    public async Task MigrateAsync_CreatesVersionedSchemaWithForeignKeysAndWal_AndIsIdempotent()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();

        await fixture.Migrator.MigrateAsync();
        await using var connection = await fixture.Database.OpenAsync();

        await using var tables = connection.CreateCommand();
        tables.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('SchemaVersions', 'VideoSources', 'DetectionZones', 'StrategyProfiles', 'ModelPackages', 'AlarmEvents', 'ConfigurationChanges');";
        Assert.Equal(7L, (long)(await tables.ExecuteScalarAsync())!);

        await using var version = connection.CreateCommand();
        version.CommandText = "SELECT COUNT(*) FROM SchemaVersions WHERE Version = 1;";
        Assert.Equal(1L, (long)(await version.ExecuteScalarAsync())!);

        await using var journal = connection.CreateCommand();
        journal.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", ((string)(await journal.ExecuteScalarAsync())!).ToLowerInvariant());

        await using var foreignKeys = connection.CreateCommand();
        foreignKeys.CommandText = "PRAGMA foreign_keys;";
        Assert.Equal(1L, (long)(await foreignKeys.ExecuteScalarAsync())!);

        await using var invalidZone = connection.CreateCommand();
        invalidZone.CommandText = "INSERT INTO DetectionZones (ZoneId, VideoSourceId, Name, NormalizedPolygonJson, Enabled, UpdatedAt) VALUES ($id, $source, $name, $json, 1, $updated);";
        invalidZone.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
        invalidZone.Parameters.AddWithValue("$source", "missing-source");
        invalidZone.Parameters.AddWithValue("$name", "Restricted");
        invalidZone.Parameters.AddWithValue("$json", "[]");
        invalidZone.Parameters.AddWithValue("$updated", DateTimeOffset.UnixEpoch.ToString("O"));
        await Assert.ThrowsAsync<SqliteException>(() => invalidZone.ExecuteNonQueryAsync());
    }

    [Fact]
    public void ResolveDatabasePath_UsesApplicationBaseDirectoryForRelativeStorage()
    {
        var paths = new AppPaths("Data/yolo-safe.db");

        Assert.Equal(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Data", "yolo-safe.db")),
            paths.DatabasePath);
    }

    [Fact]
    public async Task MigrateAsync_UpgradesPopulatedV1DatabaseThroughV3WithoutLosingModelData()
    {
        var directory = Path.Combine(Path.GetTempPath(), "YoloSafeV1MigrationTests", Guid.NewGuid().ToString("N"));
        var database = new SqliteDatabase(Path.Combine(directory, "v1.db"));
        try
        {
            await using (var connection = await database.OpenAsync())
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = @"
CREATE TABLE SchemaVersions (Version INTEGER NOT NULL PRIMARY KEY, AppliedAt TEXT NOT NULL);
INSERT INTO SchemaVersions VALUES (1, '1970-01-01T00:00:00.0000000+00:00');
CREATE TABLE VideoSources (VideoSourceId TEXT NOT NULL PRIMARY KEY, Name TEXT NOT NULL, SourceType TEXT NOT NULL, Address TEXT NOT NULL, EncryptedCredential TEXT NULL, Enabled INTEGER NOT NULL, ReconnectOptionsJson TEXT NOT NULL, UpdatedAt TEXT NOT NULL);
CREATE TABLE DetectionZones (ZoneId TEXT NOT NULL PRIMARY KEY, VideoSourceId TEXT NOT NULL, Name TEXT NOT NULL, NormalizedPolygonJson TEXT NOT NULL, Enabled INTEGER NOT NULL, UpdatedAt TEXT NOT NULL, FOREIGN KEY (VideoSourceId) REFERENCES VideoSources(VideoSourceId) ON DELETE CASCADE);
CREATE TABLE StrategyProfiles (ViolationType TEXT NOT NULL PRIMARY KEY, StrategyType TEXT NOT NULL, ConfigurationJson TEXT NOT NULL, Enabled INTEGER NOT NULL, UpdatedAt TEXT NOT NULL);
CREATE TABLE ModelPackages (PackageId TEXT NOT NULL PRIMARY KEY, Purpose TEXT NOT NULL, Name TEXT NOT NULL, Version TEXT NOT NULL, OnnxRelativePath TEXT NOT NULL, LabelsJson TEXT NOT NULL, Sha256 TEXT NOT NULL, License TEXT NOT NULL, Source TEXT NOT NULL, IsActive INTEGER NOT NULL, UpdatedAt TEXT NOT NULL);
CREATE TABLE AlarmEvents (EventId TEXT NOT NULL PRIMARY KEY, VideoSourceId TEXT NOT NULL, TrackId INTEGER NOT NULL, ViolationType TEXT NOT NULL, FirstSeenAt TEXT NOT NULL, TriggeredAt TEXT NOT NULL, EndedAt TEXT NULL, MaximumConfidence REAL NOT NULL, StrategyProfileSnapshot TEXT NOT NULL, ModelManifestSnapshot TEXT NOT NULL, SnapshotRelativePath TEXT NULL, EvidenceSaved INTEGER NOT NULL, Disposition INTEGER NOT NULL, DispositionBy TEXT NULL, DisposedAt TEXT NULL, FOREIGN KEY (VideoSourceId) REFERENCES VideoSources(VideoSourceId));
CREATE TABLE ConfigurationChanges (ChangeId TEXT NOT NULL PRIMARY KEY, ConfigurationKey TEXT NOT NULL, OldValue TEXT NULL, NewValue TEXT NULL, ChangedBy TEXT NOT NULL, ChangedAt TEXT NOT NULL);
CREATE INDEX IX_AlarmEvents_TriggeredAt ON AlarmEvents(TriggeredAt DESC);
CREATE UNIQUE INDEX UX_ModelPackages_ActivePurpose ON ModelPackages(Purpose) WHERE IsActive = 1;
INSERT INTO ModelPackages VALUES ('11111111-1111-1111-1111-111111111111', 'PersonPhoneDetector', 'Existing v1 model', '1.0', 'Models/model.onnx', '[""person"",""cell phone""]', 'AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA', 'Apache-2.0', 'reviewed', 0, '1970-01-01T00:00:00.0000000+00:00');";
                await command.ExecuteNonQueryAsync();
            }

            var migrator = new SchemaMigrator(database);
            await migrator.MigrateAsync();
            await migrator.MigrateAsync();
            await using var verify = await database.OpenAsync();
            await using var versions = verify.CreateCommand();
            versions.CommandText = "SELECT group_concat(Version, ',') FROM SchemaVersions ORDER BY Version;";
            Assert.Equal("1,2,3", await versions.ExecuteScalarAsync());
            await using var model = verify.CreateCommand();
            model.CommandText = "SELECT Name, ValidationStatus, ManifestJson, ImportState FROM ModelPackages WHERE PackageId = '11111111-1111-1111-1111-111111111111';";
            await using var reader = await model.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("Existing v1 model", reader.GetString(0));
            Assert.Equal("BaselineOnly", reader.GetString(1));
            Assert.Equal("{}", reader.GetString(2));
            Assert.Equal("Ready", reader.GetString(3));
            await using var index = verify.CreateCommand();
            index.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name IN ('IX_AlarmEvents_TriggeredAt','UX_ModelPackages_ActivePurpose','IX_ModelActivationHistory_PurposeSequence');";
            Assert.Equal(3L, await index.ExecuteScalarAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
