using System.Text.Json;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Services;

public sealed class DetectionZoneService(
    IConfigurationRepository repository,
    CameraConfigurationService cameraService,
    TimeProvider timeProvider)
{
    private static readonly string[] SupportedStrategies = ["Phone", "Helmet"];
    private static readonly string[] SupportedStrokeStyles = ["Solid", "Dashed", "Dotted", "DashDot"];

    public async Task<IReadOnlyList<DetectionZoneDto>> GetAllAsync(string cameraId, CancellationToken cancellationToken)
    {
        await RequireCameraAsync(cameraId, cancellationToken);
        return (await repository.GetZonesAsync(cameraId, cancellationToken)).Select(Map).ToArray();
    }

    public async Task<DetectionZoneDto> SaveAsync(string cameraId, Guid? zoneId,
        SaveDetectionZoneRequest request, CancellationToken cancellationToken)
    {
        await RequireCameraAsync(cameraId, cancellationToken);
        Validate(request);
        if (zoneId is not null && !(await repository.GetZonesAsync(cameraId, cancellationToken)).Any(zone => zone.ZoneId == zoneId))
            throw new KeyNotFoundException($"Detection zone '{zoneId:D}' was not found for camera '{cameraId}'.");

        var now = timeProvider.GetUtcNow();
        var zone = new DetectionZoneConfiguration(
            zoneId ?? Guid.NewGuid(), cameraId, request.Name.Trim(),
            JsonSerializer.Serialize(request.Points.Select(point => new[] { point.X, point.Y })),
            request.Enabled, now,
            JsonSerializer.Serialize(request.StrategyTypes.Distinct(StringComparer.OrdinalIgnoreCase)),
            request.StrokeColor.ToUpperInvariant(), request.StrokeStyle);
        await repository.SaveZoneAsync(zone, cancellationToken);
        await repository.RecordAuditAsync($"detection-zone.{zone.ZoneId:D}", null, "configuration-updated", "web", now, sensitive: false, cancellationToken);
        return Map(zone);
    }

    public async Task<bool> DeleteAsync(string cameraId, Guid zoneId, string changedBy, CancellationToken cancellationToken)
    {
        await RequireCameraAsync(cameraId, cancellationToken);
        if (!(await repository.GetZonesAsync(cameraId, cancellationToken)).Any(zone => zone.ZoneId == zoneId)) return false;
        return await repository.DeleteDetectionZoneAsync(zoneId, changedBy, timeProvider.GetUtcNow(), cancellationToken);
    }

    private async Task RequireCameraAsync(string cameraId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cameraId);
        if (await cameraService.GetAsync(cameraId, cancellationToken) is null)
            throw new KeyNotFoundException($"Camera '{cameraId}' was not found.");
    }

    private static void Validate(SaveDetectionZoneRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        if (request.Points is null || request.Points.Count < 3)
            throw new ArgumentException("A detection zone requires at least three points.", nameof(request));
        if (request.Points.Any(point => !float.IsFinite(point.X) || !float.IsFinite(point.Y) || point.X is < 0 or > 1 || point.Y is < 0 or > 1))
            throw new ArgumentException("Every detection-zone point must be inside the video frame.", nameof(request));
        var strategies = request.StrategyTypes?.Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
        if (strategies.Length == 0 || strategies.Any(strategy => !SupportedStrategies.Contains(strategy, StringComparer.OrdinalIgnoreCase)))
            throw new ArgumentException("Select at least one supported strategy: Phone or Helmet.", nameof(request));
        if (request.StrokeColor is null || request.StrokeColor.Length != 7 || request.StrokeColor[0] != '#' ||
            !request.StrokeColor.AsSpan(1).ToString().All(Uri.IsHexDigit))
            throw new ArgumentException("Stroke color must be a hexadecimal color such as #32D6F4.", nameof(request));
        if (!SupportedStrokeStyles.Contains(request.StrokeStyle, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Unsupported detection-zone stroke style.", nameof(request));
        if (HasSelfIntersection(request.Points))
            throw new ArgumentException("Detection-zone edges cannot intersect each other.", nameof(request));
    }

    private static bool HasSelfIntersection(IReadOnlyList<ZonePointDto> points)
    {
        for (var first = 0; first < points.Count; first++)
        for (var second = first + 1; second < points.Count; second++)
        {
            var firstNext = (first + 1) % points.Count;
            var secondNext = (second + 1) % points.Count;
            if (first == second || firstNext == second || secondNext == first) continue;
            if (Intersects(points[first], points[firstNext], points[second], points[secondNext])) return true;
        }
        return false;
    }

    private static bool Intersects(ZonePointDto a, ZonePointDto b, ZonePointDto c, ZonePointDto d)
    {
        static float Cross(ZonePointDto p, ZonePointDto q, ZonePointDto r) =>
            ((q.X - p.X) * (r.Y - p.Y)) - ((q.Y - p.Y) * (r.X - p.X));
        var abC = Cross(a, b, c); var abD = Cross(a, b, d);
        var cdA = Cross(c, d, a); var cdB = Cross(c, d, b);
        return Math.Sign(abC) != Math.Sign(abD) && Math.Sign(cdA) != Math.Sign(cdB);
    }

    internal static DetectionZoneDto Map(DetectionZoneConfiguration zone)
    {
        var coordinates = JsonSerializer.Deserialize<float[][]>(zone.NormalizedPolygonJson) ?? [];
        var strategies = JsonSerializer.Deserialize<string[]>(zone.StrategyTypesJson) ?? [];
        return new DetectionZoneDto(zone.ZoneId, zone.VideoSourceId, zone.Name, zone.Enabled,
            coordinates.Where(point => point.Length == 2).Select(point => new ZonePointDto(point[0], point[1])).ToArray(),
            strategies, zone.StrokeColor, zone.StrokeStyle, zone.UpdatedAt);
    }
}
