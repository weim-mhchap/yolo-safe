using YoloSafe.Server.Authentication;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Endpoints;

public static class RoleEndpoints
{
    public static IEndpointRouteBuilder MapRoleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var roles = endpoints.MapGroup("/api/roles");
        roles.MapGet("/", (RoleService service, CancellationToken token) => service.GetAllAsync(token)).RequirePermission(YoloSafePermissions.RoleView);
        roles.MapGet("/permissions", (RoleService service) => service.GetPermissionCatalog()).RequirePermission(YoloSafePermissions.RoleView);
        roles.MapPost("/", (SaveRoleRequest request, RoleService service, CancellationToken token) => SaveAsync(null, request, service, token))
            .RequireAuthorization(policy => policy.RequireClaim("permission", YoloSafePermissions.RoleCreate).RequireClaim("permission", YoloSafePermissions.RolePermissionsAssign));
        roles.MapPut("/{key}", (string key, UpdateRoleRequest request, RoleService service, CancellationToken token) => service.UpdateAsync(key, request, token)).RequirePermission(YoloSafePermissions.RoleEdit);
        roles.MapPut("/{key}/permissions", (string key, UpdateRolePermissionsRequest request, RoleService service, CancellationToken token) => service.UpdatePermissionsAsync(key, request, token)).RequirePermission(YoloSafePermissions.RolePermissionsAssign);
        roles.MapDelete("/{key}", DeleteAsync).RequirePermission(YoloSafePermissions.RoleDelete);
        return endpoints;
    }

    private static async Task<IResult> SaveAsync(string? key, SaveRoleRequest request, RoleService service, CancellationToken token)
    {
        var role = await service.SaveAsync(key, request, token);
        return key is null ? Results.Created($"/api/roles/{role.Key}", role) : Results.Ok(role);
    }

    private static async Task<IResult> DeleteAsync(string key, RoleService service, CancellationToken token)
    {
        await service.DeleteAsync(key, token);
        return Results.NoContent();
    }
}
