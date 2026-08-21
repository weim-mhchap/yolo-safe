using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace YoloSafe.Server.Authentication;

public sealed class TokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    JwtTokenService tokens,
    UserAccountRepository users,
    RoleRepository roles) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "YoloSafeBearer";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = ReadBearerToken();
        if (string.IsNullOrWhiteSpace(token)) return AuthenticateResult.NoResult();
        var principal = tokens.Validate(token);
        if (principal is null) return AuthenticateResult.Fail("The access token is invalid or expired.");
        if (!Guid.TryParse(principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var userId))
            return AuthenticateResult.Fail("The access token subject is invalid.");
        var user = await users.FindByIdAsync(userId, Context.RequestAborted);
        if (user is not { Enabled: true } || !principal.IsInRole(user.Role))
            return AuthenticateResult.Fail("The account is unavailable or its role has changed.");
        var role = await roles.FindAsync(user.Role, Context.RequestAborted);
        if (role is null) return AuthenticateResult.Fail("The account role is unavailable.");
        var identity = new System.Security.Claims.ClaimsIdentity(
            principal.Claims.Where(claim => claim.Type != "permission"), SchemeName,
            System.Security.Claims.ClaimTypes.Name, System.Security.Claims.ClaimTypes.Role);
        var permissions = PermissionDependencies.Expand(role.Permissions);
        identity.AddClaims(permissions.Select(permission => new System.Security.Claims.Claim("permission", permission)));
        return AuthenticateResult.Success(new AuthenticationTicket(new System.Security.Claims.ClaimsPrincipal(identity), SchemeName));
    }

    private string? ReadBearerToken()
    {
        var authorization = Request.Headers.Authorization.FirstOrDefault();
        if (authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true) return authorization[7..].Trim();
        var path = Request.Path.Value ?? string.Empty;
        var queryAllowed = path.StartsWith("/hubs/", StringComparison.OrdinalIgnoreCase) ||
                           path.EndsWith("/stream", StringComparison.OrdinalIgnoreCase) ||
                           path.Contains("/evidence/", StringComparison.OrdinalIgnoreCase);
        return queryAllowed ? Request.Query["access_token"].FirstOrDefault() : null;
    }
}
