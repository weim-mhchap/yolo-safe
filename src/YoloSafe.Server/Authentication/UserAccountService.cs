using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Authentication;

public sealed class UserAccountService(UserAccountRepository users, RoleRepository roles, PasswordHashService passwords, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<UserAccountDto>> GetAllAsync(CancellationToken token) =>
        (await users.GetAllAsync(token)).Select(ToDto).ToArray();

    public async Task<UserAccountDto> SaveAsync(Guid? id, SaveUserAccountRequest request, CancellationToken token)
    {
        Validate(request, id is null);
        if (await roles.FindAsync(request.Role, token) is null) throw new ArgumentException("选择的角色不存在。");
        var now = timeProvider.GetUtcNow();
        var existing = id is null ? null : await users.FindByIdAsync(id.Value, token)
            ?? throw new KeyNotFoundException($"User '{id:D}' was not found.");
        var duplicate = await users.FindByUsernameAsync(request.Username.Trim(), token);
        if (duplicate is not null && duplicate.Id != id) throw new ArgumentException("The username is already in use.");
        if (existing is { Role: YoloSafeRoles.Administrator } &&
            (request.Role != YoloSafeRoles.Administrator || !request.Enabled) &&
            await CountEnabledAdministratorsAsync(token) <= 1)
            throw new InvalidOperationException("The last enabled administrator cannot be disabled or demoted.");

        var passwordHash = string.IsNullOrWhiteSpace(request.Password)
            ? existing!.PasswordHash
            : passwords.Hash(request.Password);
        var user = new UserAccount(id ?? Guid.NewGuid(), request.Username.Trim(), request.DisplayName.Trim(), passwordHash,
            request.Role, request.Enabled, existing?.FailedAttempts ?? 0, existing?.LockedUntil, existing?.LastLoginAt,
            existing?.CreatedAt ?? now, now);
        await users.SaveAsync(user, token);
        return ToDto(user);
    }

    public async Task<UserAccountDto> UpdateAsync(Guid id, UpdateUserAccountRequest request, CancellationToken token)
    {
        var existing = await GetRequiredAsync(id, token);
        return await SaveAsync(id, new SaveUserAccountRequest(request.Username, request.DisplayName, request.Role, existing.Enabled, null), token);
    }

    public async Task<UserAccountDto> SetEnabledAsync(Guid id, bool enabled, CancellationToken token)
    {
        var existing = await GetRequiredAsync(id, token);
        return await SaveAsync(id, new SaveUserAccountRequest(existing.Username, existing.DisplayName, existing.Role, enabled, null), token);
    }

    public async Task<UserAccountDto> ResetPasswordAsync(Guid id, string password, CancellationToken token)
    {
        var existing = await GetRequiredAsync(id, token);
        return await SaveAsync(id, new SaveUserAccountRequest(existing.Username, existing.DisplayName, existing.Role, existing.Enabled, password), token);
    }

    public async Task DeleteAsync(Guid id, Guid currentUserId, CancellationToken token)
    {
        if (id == currentUserId) throw new InvalidOperationException("You cannot delete your own account.");
        var user = await users.FindByIdAsync(id, token) ?? throw new KeyNotFoundException($"User '{id:D}' was not found.");
        if (user.Role == YoloSafeRoles.Administrator && user.Enabled && await CountEnabledAdministratorsAsync(token) <= 1)
            throw new InvalidOperationException("The last enabled administrator cannot be deleted.");
        await users.DeleteAsync(id, token);
    }

    private async Task<int> CountEnabledAdministratorsAsync(CancellationToken token) =>
        (await users.GetAllAsync(token)).Count(user => user.Enabled && user.Role == YoloSafeRoles.Administrator);

    private async Task<UserAccountDto> GetRequiredAsync(Guid id, CancellationToken token) =>
        ToDto(await users.FindByIdAsync(id, token) ?? throw new KeyNotFoundException($"User '{id:D}' was not found."));

    private static void Validate(SaveUserAccountRequest request, bool passwordRequired)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Username);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DisplayName);
        if (request.Username.Trim().Length is < 3 or > 50 || request.Username.Any(character => !(char.IsLetterOrDigit(character) || character is '.' or '-' or '_')))
            throw new ArgumentException("Username must be 3-50 characters and contain only letters, digits, '.', '-' or '_'.");
        if (passwordRequired && string.IsNullOrWhiteSpace(request.Password)) throw new ArgumentException("A password is required for a new user.");
        if (!string.IsNullOrEmpty(request.Password) && (request.Password.Length < 10 || !request.Password.Any(char.IsUpper) || !request.Password.Any(char.IsLower) || !request.Password.Any(char.IsDigit)))
            throw new ArgumentException("Password must contain at least 10 characters with upper-case, lower-case and numeric characters.");
    }

    private static UserAccountDto ToDto(UserAccount user) => new(user.Id, user.Username, user.DisplayName, user.Role, user.Enabled, user.LastLoginAt, user.CreatedAt);
}
