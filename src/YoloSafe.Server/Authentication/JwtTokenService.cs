using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Authentication;

public sealed class JwtTokenService(ServerOptions options, TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public LoginResponse Issue(UserAccount user, IReadOnlyList<string> permissions)
    {
        var now = timeProvider.GetUtcNow();
        var expires = now.AddMinutes(Math.Clamp(options.AccessTokenMinutes, 5, 1440));
        var header = Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "HS256", typ = "JWT" }, JsonOptions));
        var payload = Encode(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["sub"] = user.Id.ToString("D"), ["name"] = user.DisplayName, ["preferred_username"] = user.Username,
            ["role"] = user.Role, ["permissions"] = permissions, ["iss"] = options.JwtIssuer, ["aud"] = options.JwtAudience,
            ["jti"] = Guid.NewGuid().ToString("N"), ["iat"] = now.ToUnixTimeSeconds(), ["nbf"] = now.ToUnixTimeSeconds(), ["exp"] = expires.ToUnixTimeSeconds()
        }, JsonOptions));
        var content = $"{header}.{payload}";
        var signature = Encode(HMACSHA256.HashData(Key(), Encoding.ASCII.GetBytes(content)));
        return new LoginResponse($"{content}.{signature}", expires, ToDto(user, permissions));
    }

    public ClaimsPrincipal? Validate(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            using var header = JsonDocument.Parse(Decode(parts[0]));
            if (header.RootElement.GetProperty("alg").GetString() != "HS256" ||
                header.RootElement.GetProperty("typ").GetString() != "JWT") return null;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or FormatException) { return null; }
        var content = $"{parts[0]}.{parts[1]}";
        byte[] supplied;
        try { supplied = Decode(parts[2]); } catch (FormatException) { return null; }
        var expected = HMACSHA256.HashData(Key(), Encoding.ASCII.GetBytes(content));
        if (!CryptographicOperations.FixedTimeEquals(supplied, expected)) return null;
        try
        {
            using var document = JsonDocument.Parse(Decode(parts[1]));
            var root = document.RootElement;
            if (root.GetProperty("iss").GetString() != options.JwtIssuer || root.GetProperty("aud").GetString() != options.JwtAudience) return null;
            var now = timeProvider.GetUtcNow().ToUnixTimeSeconds();
            if (root.GetProperty("exp").GetInt64() < now - 30 || root.GetProperty("nbf").GetInt64() > now + 30) return null;
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, root.GetProperty("sub").GetString()!),
                new(ClaimTypes.Name, root.GetProperty("name").GetString()!),
                new("preferred_username", root.GetProperty("preferred_username").GetString()!),
                new(ClaimTypes.Role, root.GetProperty("role").GetString()!)
            };
            foreach (var permission in root.GetProperty("permissions").EnumerateArray()) claims.Add(new("permission", permission.GetString()!));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, TokenAuthenticationHandler.SchemeName, ClaimTypes.Name, ClaimTypes.Role));
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or FormatException) { return null; }
    }

    public static AuthenticatedUserDto ToDto(UserAccount user, IReadOnlyList<string> permissions) => new(user.Id, user.Username, user.DisplayName, user.Role, permissions);
    private byte[] Key()
    {
        if (Encoding.UTF8.GetByteCount(options.JwtSigningKey) < 32) throw new InvalidOperationException("Server:JwtSigningKey must contain at least 32 UTF-8 bytes.");
        return Encoding.UTF8.GetBytes(options.JwtSigningKey);
    }
    private static string Encode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] Decode(string value) => Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight((value.Length + 3) / 4 * 4, '='));
}
