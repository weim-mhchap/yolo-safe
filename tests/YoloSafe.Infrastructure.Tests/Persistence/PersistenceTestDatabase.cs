using YoloSafe.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace YoloSafe.Infrastructure.Tests.Persistence;

internal sealed class PersistenceTestDatabase : IAsyncDisposable
{
    private readonly string _directory;

    private PersistenceTestDatabase(string directory, SqliteDatabase database, SchemaMigrator migrator)
    {
        _directory = directory;
        Database = database;
        Migrator = migrator;
    }

    public SqliteDatabase Database { get; }

    public SchemaMigrator Migrator { get; }

    public static async Task<PersistenceTestDatabase> CreateAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "YoloSafeTests", Guid.NewGuid().ToString("N"));
        var database = new SqliteDatabase(Path.Combine(directory, "yolo-safe.db"));
        var result = new PersistenceTestDatabase(directory, database, new SchemaMigrator(database));
        await result.Migrator.MigrateAsync();
        return result;
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }

        return ValueTask.CompletedTask;
    }
}
