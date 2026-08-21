using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;
using YoloSafe.Infrastructure.Storage;
using YoloSafe.Server.Contracts;
using YoloSafe.Server.Services;
using System.Security.Claims;
using YoloSafe.Server.Authentication;

namespace YoloSafe.Server.Endpoints;

public static class AlarmEndpoints
{
    public static IEndpointRouteBuilder MapAlarmEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var alarms = endpoints.MapGroup("/api/alarms");
        alarms.MapGet("/", SearchAsync).RequireAuthorization(AuthPolicies.AlarmView);
        alarms.MapPut("/{id:guid}/confirm", (Guid id, IAlarmRepository repository, TimeProvider timeProvider, HttpContext context, CancellationToken token) => SetDispositionAsync(id, AlarmDisposition.Confirmed, repository, timeProvider, context, token)).RequirePermission(YoloSafePermissions.AlarmConfirm);
        alarms.MapPut("/{id:guid}/false-positive", (Guid id, IAlarmRepository repository, TimeProvider timeProvider, HttpContext context, CancellationToken token) => SetDispositionAsync(id, AlarmDisposition.FalsePositive, repository, timeProvider, context, token)).RequirePermission(YoloSafePermissions.AlarmFalsePositive);
        alarms.MapGet("/{id:guid}/evidence/{variant}", GetEvidenceAsync).RequirePermission(YoloSafePermissions.AlarmEvidenceView);
        return endpoints;
    }

    private static async Task<PagedResult<AlarmEventDto>> SearchAsync(
        string? cameraId, string? type, string? status, DateTimeOffset? from, DateTimeOffset? to,
        int? page, int? pageSize, IAlarmRepository repository, CameraConfigurationService cameraService,
        TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        AlarmDisposition? disposition = status?.ToLowerInvariant() switch
        {
            "pending" => AlarmDisposition.Unhandled,
            "confirmed" => AlarmDisposition.Confirmed,
            "false-positive" => AlarmDisposition.FalsePositive,
            null or "" => null,
            _ => throw new ArgumentException("status must be pending, confirmed, or false-positive.")
        };
        if (from is not null && to is not null && from > to) throw new ArgumentException("from must be earlier than to.");
        var normalizedPage = Math.Max(1, page ?? 1);
        var normalizedPageSize = Math.Clamp(pageSize ?? 10, 1, 200);
        var filter = new AlarmFilter(cameraId, type, disposition, from, to);
        var items = await repository.SearchAsync(filter, normalizedPage, normalizedPageSize, cancellationToken);
        var total = await repository.CountAsync(filter, cancellationToken);
        var names = (await cameraService.GetAllAsync(cancellationToken))
            .ToDictionary(camera => camera.Id, camera => camera.Name, StringComparer.OrdinalIgnoreCase);
        return new PagedResult<AlarmEventDto>(
            items.Select(item => SituationService.MapAlarm(item, names, timeProvider.GetUtcNow())).ToArray(),
            normalizedPage, normalizedPageSize, total);
    }

    private static async Task<IResult> SetDispositionAsync(
        Guid id, AlarmDisposition disposition, IAlarmRepository repository,
        TimeProvider timeProvider, HttpContext context, CancellationToken cancellationToken)
    {
        var disposedBy = context.User.FindFirstValue("preferred_username") ?? context.User.Identity?.Name ?? "authenticated-user";
        await repository.SetDispositionAsync(id, disposition, disposedBy, timeProvider.GetUtcNow(), cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> GetEvidenceAsync(
        Guid id, string variant, IAlarmRepository repository, IHostEnvironment environment,
        CancellationToken cancellationToken)
    {
        var alarm = await repository.GetAsync(id, cancellationToken);
        if (alarm is null) return Results.NotFound();
        if (!alarm.EvidenceSaved || string.IsNullOrWhiteSpace(alarm.SnapshotRelativePath))
            return Results.NotFound(new { title = "Alarm evidence is unavailable." });

        var relativePath = variant.ToLowerInvariant() switch
        {
            "original" => alarm.SnapshotRelativePath,
            "inference" => SnapshotPathConvention.GetInferencePath(alarm.SnapshotRelativePath),
            _ => null
        };
        if (relativePath is null) return Results.BadRequest(new { title = "variant must be original or inference." });

        var dataRoot = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "Data"));
        var fullPath = Path.GetFullPath(Path.Combine(dataRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var relativeToRoot = Path.GetRelativePath(dataRoot, fullPath);
        if (relativeToRoot == ".." || relativeToRoot.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            return Results.BadRequest(new { title = "Invalid evidence path." });
        if (!File.Exists(fullPath)) return Results.NotFound(new { title = "Evidence file was not found." });

        return Results.File(fullPath, "image/jpeg", enableRangeProcessing: true);
    }
}
