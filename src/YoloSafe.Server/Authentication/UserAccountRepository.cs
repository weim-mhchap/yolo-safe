using System.Globalization;
using Microsoft.Data.Sqlite;
using YoloSafe.Infrastructure.Persistence;

namespace YoloSafe.Server.Authentication;

public sealed record UserAccount(
    Guid Id, string Username, string DisplayName, string PasswordHash, string Role, bool Enabled,
    int FailedAttempts, DateTimeOffset? LockedUntil, DateTimeOffset? LastLoginAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed class UserAccountRepository(SqliteDatabase database)
{
    public async Task<UserAccount?> FindByUsernameAsync(string username, CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserId, Username, DisplayName, PasswordHash, Role, Enabled, FailedAttempts, LockedUntil, LastLoginAt, CreatedAt, UpdatedAt FROM Users WHERE Username = $username LIMIT 1;";
        command.Parameters.AddWithValue("$username", username);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token) ? Map(reader) : null;
    }

    public async Task<UserAccount?> FindByIdAsync(Guid id, CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserId, Username, DisplayName, PasswordHash, Role, Enabled, FailedAttempts, LockedUntil, LastLoginAt, CreatedAt, UpdatedAt FROM Users WHERE UserId = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<UserAccount>> GetAllAsync(CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT UserId, Username, DisplayName, PasswordHash, Role, Enabled, FailedAttempts, LockedUntil, LastLoginAt, CreatedAt, UpdatedAt FROM Users ORDER BY Username;";
        var users = new List<UserAccount>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) users.Add(Map(reader));
        return users;
    }

    public async Task<int> CountAsync(CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Users;";
        return Convert.ToInt32(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
    }

    public async Task SaveAsync(UserAccount user, CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = @"INSERT INTO Users (UserId, Username, DisplayName, PasswordHash, Role, Enabled, FailedAttempts, LockedUntil, LastLoginAt, CreatedAt, UpdatedAt)
VALUES ($id, $username, $displayName, $passwordHash, $role, $enabled, $failed, $locked, $lastLogin, $created, $updated)
ON CONFLICT(UserId) DO UPDATE SET Username=excluded.Username, DisplayName=excluded.DisplayName, PasswordHash=excluded.PasswordHash, Role=excluded.Role, Enabled=excluded.Enabled, FailedAttempts=excluded.FailedAttempts, LockedUntil=excluded.LockedUntil, LastLoginAt=excluded.LastLoginAt, UpdatedAt=excluded.UpdatedAt;";
        command.Parameters.AddWithValue("$id", user.Id.ToString("D"));
        command.Parameters.AddWithValue("$username", user.Username);
        command.Parameters.AddWithValue("$displayName", user.DisplayName);
        command.Parameters.AddWithValue("$passwordHash", user.PasswordHash);
        command.Parameters.AddWithValue("$role", user.Role);
        command.Parameters.AddWithValue("$enabled", user.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$failed", user.FailedAttempts);
        command.Parameters.AddWithValue("$locked", user.LockedUntil is null ? DBNull.Value : Store(user.LockedUntil.Value));
        command.Parameters.AddWithValue("$lastLogin", user.LastLoginAt is null ? DBNull.Value : Store(user.LastLoginAt.Value));
        command.Parameters.AddWithValue("$created", Store(user.CreatedAt));
        command.Parameters.AddWithValue("$updated", Store(user.UpdatedAt));
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task DeleteAsync(Guid id, CancellationToken token)
    {
        await using var connection = await database.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Users WHERE UserId = $id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        await command.ExecuteNonQueryAsync(token);
    }

    private static UserAccount Map(SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetInt64(5) != 0,
        reader.GetInt32(6), ReadNullable(reader, 7), ReadNullable(reader, 8), Read(reader.GetString(9)), Read(reader.GetString(10)));
    private static string Store(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset Read(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static DateTimeOffset? ReadNullable(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : Read(reader.GetString(ordinal));
}
