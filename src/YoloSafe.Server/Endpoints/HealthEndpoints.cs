using YoloSafe.Infrastructure.Persistence;

namespace YoloSafe.Server.Endpoints;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/", () => Results.Ok(new
        {
            service = "YoloSafe.Server",
            version = "0.2.0",
            health = "/health",
            signalR = "/hubs/monitoring",
            streamTransport = "websocket-jpeg"
        }));
        endpoints.MapGet("/health", CheckAsync);
        return endpoints;
    }

    private static async Task<IResult> CheckAsync(SqliteDatabase database, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1;";
        await command.ExecuteScalarAsync(cancellationToken);
        return Results.Ok(new { status = "Healthy", database = "Connected", utc = DateTimeOffset.UtcNow });
    }
}
