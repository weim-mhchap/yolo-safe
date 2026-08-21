using YoloSafe.Server.Hubs;
using YoloSafe.Server.Services;
using YoloSafe.Server.Authentication;

namespace YoloSafe.Server.Endpoints;

public static class MonitoringEndpoints
{
    public static IEndpointRouteBuilder MapMonitoringEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/monitoring/snapshot", (SituationService service, CancellationToken cancellationToken) =>
            service.GetSnapshotAsync(cancellationToken)).RequireAuthorization(AuthPolicies.Monitor);
        endpoints.MapHub<MonitoringHub>("/hubs/monitoring").RequireAuthorization(AuthPolicies.Monitor);
        return endpoints;
    }
}
