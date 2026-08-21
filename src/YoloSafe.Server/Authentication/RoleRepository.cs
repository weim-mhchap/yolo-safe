using System.Globalization;
using System.Text.Json;
using YoloSafe.Infrastructure.Persistence;

namespace YoloSafe.Server.Authentication;

public sealed record RoleDefinition(string Key, string Name, string Description, bool IsSystem,
    IReadOnlyList<string> Permissions, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed class RoleRepository(SqliteDatabase database)
{
    public async Task<IReadOnlyList<RoleDefinition>> GetAllAsync(CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT RoleKey, Name, Description, IsSystem, PermissionsJson, CreatedAt, UpdatedAt FROM Roles ORDER BY IsSystem DESC, Name;";
        var roles = new List<RoleDefinition>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) roles.Add(Map(reader));
        return roles;
    }

    public async Task<RoleDefinition?> FindAsync(string key, CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT RoleKey, Name, Description, IsSystem, PermissionsJson, CreatedAt, UpdatedAt FROM Roles WHERE RoleKey=$key LIMIT 1;";
        command.Parameters.AddWithValue("$key", key);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token) ? Map(reader) : null;
    }

    public async Task SaveAsync(RoleDefinition role, CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = @"INSERT INTO Roles (RoleKey, Name, Description, IsSystem, PermissionsJson, CreatedAt, UpdatedAt)
VALUES ($key,$name,$description,$system,$permissions,$created,$updated)
ON CONFLICT(RoleKey) DO UPDATE SET Name=excluded.Name, Description=excluded.Description,
PermissionsJson=excluded.PermissionsJson, UpdatedAt=excluded.UpdatedAt;";
        command.Parameters.AddWithValue("$key", role.Key);
        command.Parameters.AddWithValue("$name", role.Name);
        command.Parameters.AddWithValue("$description", role.Description);
        command.Parameters.AddWithValue("$system", role.IsSystem ? 1 : 0);
        command.Parameters.AddWithValue("$permissions", JsonSerializer.Serialize(role.Permissions));
        command.Parameters.AddWithValue("$created", Store(role.CreatedAt));
        command.Parameters.AddWithValue("$updated", Store(role.UpdatedAt));
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task DeleteAsync(string key, CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Roles WHERE RoleKey=$key;";
        command.Parameters.AddWithValue("$key", key);
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task<int> CountUsersAsync(string key, CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Users WHERE Role=$key;";
        command.Parameters.AddWithValue("$key", key);
        return Convert.ToInt32(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
    }

    private static RoleDefinition Map(Microsoft.Data.Sqlite.SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3) != 0,
        JsonSerializer.Deserialize<string[]>(reader.GetString(4)) ?? [], Read(reader.GetString(5)), Read(reader.GetString(6)));
    private static string Store(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset Read(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
