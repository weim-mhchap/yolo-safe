using YoloSafe.Server.Authentication;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/api/auth");
        auth.MapPost("/login", LoginAsync).AllowAnonymous();
        auth.MapGet("/me", MeAsync).RequireAuthorization();
        return endpoints;
    }

    private static async Task<IResult> LoginAsync(LoginRequest request, AuthenticationService service, CancellationToken token)
    {
        var response = await service.LoginAsync(request, token);
        return response is null ? Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "用户名或密码错误", detail: "账号可能已锁定，请稍后重试或联系管理员。") : Results.Ok(response);
    }

    private static async Task<IResult> MeAsync(HttpContext context, AuthenticationService service, CancellationToken token)
    {
        var user = await service.GetCurrentAsync(context.User, token);
        return user is null ? Results.Unauthorized() : Results.Ok(user);
    }
}
