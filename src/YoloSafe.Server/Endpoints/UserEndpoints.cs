using System.Security.Claims;
using YoloSafe.Server.Authentication;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Endpoints;

public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var users = endpoints.MapGroup("/api/users");
        users.MapGet("/", (UserAccountService service, CancellationToken token) => service.GetAllAsync(token)).RequirePermission(YoloSafePermissions.UserView);
        users.MapPost("/", async (SaveUserAccountRequest request, UserAccountService service, CancellationToken token) =>
        {
            var user = await service.SaveAsync(null, request, token);
            return Results.Created($"/api/users/{user.Id:D}", user);
        }).RequirePermission(YoloSafePermissions.UserCreate);
        users.MapPut("/{id:guid}", (Guid id, UpdateUserAccountRequest request, UserAccountService service, CancellationToken token) => service.UpdateAsync(id, request, token)).RequirePermission(YoloSafePermissions.UserEdit);
        users.MapPut("/{id:guid}/enabled", (Guid id, SetUserEnabledRequest request, UserAccountService service, CancellationToken token) => service.SetEnabledAsync(id, request.Enabled, token)).RequirePermission(YoloSafePermissions.UserEnable);
        users.MapPut("/{id:guid}/password", (Guid id, ResetUserPasswordRequest request, UserAccountService service, CancellationToken token) => service.ResetPasswordAsync(id, request.Password, token)).RequirePermission(YoloSafePermissions.UserPasswordReset);
        users.MapDelete("/{id:guid}", DeleteAsync).RequirePermission(YoloSafePermissions.UserDelete);
        return endpoints;
    }

    private static async Task<IResult> DeleteAsync(Guid id, HttpContext context, UserAccountService service, CancellationToken token)
    {
        var currentId = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await service.DeleteAsync(id, currentId, token);
        return Results.NoContent();
    }
}
