using Microsoft.Data.Sqlite;
using Xunit;
using YoloSafe.Infrastructure.Paths;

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
}
