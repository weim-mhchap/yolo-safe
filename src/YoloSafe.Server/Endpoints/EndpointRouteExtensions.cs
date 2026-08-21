namespace YoloSafe.Server.Endpoints;

public static class EndpointRouteExtensions
{
    public static RouteHandlerBuilder RequirePermission(this RouteHandlerBuilder endpoint, string permission) =>
        endpoint.RequireAuthorization(policy => policy.RequireClaim("permission", permission));

    public static IEndpointRouteBuilder MapYoloSafeEndpoints(this IEndpointRouteBuilder endpoints) => endpoints
        .MapHealthEndpoints()
        .MapAuthEndpoints()
        .MapMonitoringEndpoints()
        .MapCameraEndpoints()
        .MapAlarmEndpoints()
        .MapUserEndpoints()
        .MapRoleEndpoints();
}
