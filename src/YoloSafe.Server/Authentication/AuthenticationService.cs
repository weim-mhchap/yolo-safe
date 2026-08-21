using System.Security.Claims;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Authentication;

public sealed class AuthenticationService(
    UserAccountRepository users,
    PasswordHashService passwords,
    JwtTokenService tokens,
    RoleRepository roles,
    TimeProvider timeProvider,
    ILogger<AuthenticationService> logger)
{
    public async Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Username);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Password);
        var now = timeProvider.GetUtcNow();
        var user = await users.FindByUsernameAsync(request.Username.Trim(), token);
        if (user is null) { logger.LogWarning("Login rejected for unknown user Username={Username}", request.Username.Trim()); return null; }
        if (!user.Enabled || user.LockedUntil > now) { logger.LogWarning("Login rejected for unavailable account UserId={UserId}", user.Id); return null; }
        if (!passwords.Verify(request.Password, user.PasswordHash))
        {
            var failures = user.FailedAttempts + 1;
            DateTimeOffset? lockedUntil = failures >= 5 ? now.AddMinutes(10) : null;
            await users.SaveAsync(user with { FailedAttempts = failures >= 5 ? 0 : failures, LockedUntil = lockedUntil, UpdatedAt = now }, token);
            logger.LogWarning("Login rejected for invalid credential UserId={UserId} Locked={Locked}", user.Id, lockedUntil is not null);
            return null;
        }
        user = user with { FailedAttempts = 0, LockedUntil = null, LastLoginAt = now, UpdatedAt = now };
        await users.SaveAsync(user, token);
        logger.LogInformation("Login succeeded UserId={UserId} Role={Role}", user.Id, user.Role);
        var role = await roles.FindAsync(user.Role, token);
        if (role is null) { logger.LogWarning("Login rejected because role is missing UserId={UserId} Role={Role}", user.Id, user.Role); return null; }
        return tokens.Issue(user, PermissionDependencies.Expand(role.Permissions));
    }

    public async Task<AuthenticatedUserDto?> GetCurrentAsync(ClaimsPrincipal principal, CancellationToken token)
    {
        if (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        var user = await users.FindByIdAsync(id, token);
        if (user is not { Enabled: true }) return null;
        var role = await roles.FindAsync(user.Role, token);
        return role is null ? null : JwtTokenService.ToDto(user, PermissionDependencies.Expand(role.Permissions));
    }

    public async Task SeedAdminAsync(ServerOptions options, CancellationToken token)
    {
        if (await users.CountAsync(token) > 0) return;
        if (string.IsNullOrWhiteSpace(options.BootstrapAdminUsername) || string.IsNullOrWhiteSpace(options.BootstrapAdminPassword))
            throw new InvalidOperationException("The first administrator requires Server:BootstrapAdminUsername and Server:BootstrapAdminPassword.");
        var now = timeProvider.GetUtcNow();
        await users.SaveAsync(new UserAccount(Guid.NewGuid(), options.BootstrapAdminUsername.Trim(), "系统管理员",
            passwords.Hash(options.BootstrapAdminPassword), YoloSafeRoles.Administrator, true, 0, null, null, now, now), token);
        logger.LogWarning("Bootstrap administrator created Username={Username}. Change the bootstrap password before production deployment.", options.BootstrapAdminUsername.Trim());
    }
}
