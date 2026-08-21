using System.Globalization;
using System.Text.Json;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Infrastructure.Video;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Services;

public sealed class CameraConfigurationService(
    IConfigurationRepository repository,
    ICameraDeviceEnumerator deviceEnumerator,
    TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<CameraConfigurationDto>> GetAllAsync(CancellationToken cancellationToken)
    {
        var sources = await repository.GetVideoSourcesAsync(cancellationToken);
        return sources.Select((source, index) => Map(source, index))
            .OrderBy(camera => camera.DisplayOrder)
            .ThenBy(camera => camera.Code, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<CameraConfigurationDto?> GetAsync(string id, CancellationToken cancellationToken) =>
        (await GetAllAsync(cancellationToken))
            .Where(source => source.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            .SingleOrDefault();

    public async Task<CameraConfigurationDto> CreateAsync(SaveCameraRequest request, CancellationToken cancellationToken)
    {
        Validate(request);
        var id = $"camera-{Guid.NewGuid():N}";
        return await SaveCoreAsync(id, request, cancellationToken);
    }

    public async Task<CameraConfigurationDto> UpdateAsync(string id, SaveCameraRequest request, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Validate(request);
        if (await GetAsync(id, cancellationToken) is null)
            throw new KeyNotFoundException($"Camera '{id}' was not found.");
        return await SaveCoreAsync(id, request, cancellationToken);
    }

    public Task<bool> DeleteAsync(string id, string changedBy, CancellationToken cancellationToken) =>
        repository.DeleteVideoSourceAsync(id, changedBy, timeProvider.GetUtcNow(), cancellationToken);

    public IReadOnlyList<DiscoveredCameraDto> DiscoverUsbDevices() =>
        deviceEnumerator.Enumerate().Select(device => new DiscoveredCameraDto(device.Index, device.Name)).ToArray();

    public async Task SeedDemoAsync(CancellationToken cancellationToken)
    {
        if ((await repository.GetVideoSourcesAsync(cancellationToken)).Count > 0) return;
        string[] names = ["东门人员通道", "二号装配线", "成品仓入口", "物料暂存区", "机加一号线", "西侧装卸区", "质量检验区", "南门通道", "危险品库"];
        for (var index = 0; index < names.Length; index++)
        {
            var sequence = index + 1;
            var metadata = new SourceMetadata($"CAM-{sequence:00}", $"rtsp://192.168.1.{100 + sequence}/Streaming/Channels/102", null, true, sequence - 1);
            await repository.SaveVideoSourceAsync(new VideoSourceConfiguration(
                $"cam-{sequence:00}", names[index], "Rtsp",
                $"rtsp://192.168.1.{100 + sequence}/Streaming/Channels/101", null,
                sequence != 9, JsonSerializer.Serialize(metadata, JsonOptions), timeProvider.GetUtcNow()), cancellationToken);
        }
    }

    private async Task<CameraConfigurationDto> SaveCoreAsync(string id, SaveCameraRequest request, CancellationToken cancellationToken)
    {
        var existing = await GetAsync(id, cancellationToken);
        var displayOrder = request.DisplayOrder ?? existing?.DisplayOrder ??
            (await GetAllAsync(cancellationToken)).Select(camera => camera.DisplayOrder).DefaultIfEmpty(-1).Max() + 1;
        var sourceType = request.SourceType.Equals("usb", StringComparison.OrdinalIgnoreCase) ? "Usb" : "Rtsp";
        var address = sourceType == "Usb"
            ? request.DeviceIndex!.Value.ToString(CultureInfo.InvariantCulture)
            : request.PrimaryUrl!.Trim();
        var metadata = new SourceMetadata(
            string.IsNullOrWhiteSpace(request.Code) ? id.ToUpperInvariant() : request.Code.Trim(),
            request.SecondaryUrl?.Trim() ?? string.Empty,
            request.DeviceIndex,
            false,
            Math.Max(0, displayOrder));
        var now = timeProvider.GetUtcNow();
        await repository.SaveVideoSourceAsync(new VideoSourceConfiguration(
            id, request.Name.Trim(), sourceType, address, null, request.Enabled,
            JsonSerializer.Serialize(metadata, JsonOptions), now), cancellationToken);
        await repository.RecordAuditAsync($"video-source.{id}", null, "configuration-updated", "web", now, sensitive: true, cancellationToken);
        return (await GetAsync(id, cancellationToken))!;
    }

    private static CameraConfigurationDto Map(VideoSourceConfiguration source, int fallbackOrder)
    {
        var metadata = ParseMetadata(source.ReconnectOptionsJson);
        var isUsb = source.SourceType.Equals("Usb", StringComparison.OrdinalIgnoreCase);
        var deviceIndex = metadata.DeviceIndex;
        if (isUsb && deviceIndex is null && int.TryParse(source.Address, CultureInfo.InvariantCulture, out var parsed)) deviceIndex = parsed;
        return new CameraConfigurationDto(
            source.VideoSourceId,
            string.IsNullOrWhiteSpace(metadata.Code) ? source.VideoSourceId.ToUpperInvariant() : metadata.Code,
            source.Name,
            isUsb ? "usb" : "rtsp",
            isUsb ? string.Empty : source.Address,
            metadata.SecondaryUrl ?? string.Empty,
            deviceIndex,
            source.Enabled,
            metadata.Demo && source.Enabled ? "online" : "offline",
            metadata.Demo,
            metadata.DisplayOrder ?? fallbackOrder,
            source.UpdatedAt);
    }

    private static SourceMetadata ParseMetadata(string json)
    {
        try { return JsonSerializer.Deserialize<SourceMetadata>(json, JsonOptions) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private static void Validate(SaveCameraRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SourceType);
        if (!request.SourceType.Equals("rtsp", StringComparison.OrdinalIgnoreCase) &&
            !request.SourceType.Equals("usb", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("SourceType must be either 'rtsp' or 'usb'.", nameof(request));
        if (request.SourceType.Equals("rtsp", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(request.PrimaryUrl))
            throw new ArgumentException("PrimaryUrl is required for an RTSP camera.", nameof(request));
        if (request.SourceType.Equals("usb", StringComparison.OrdinalIgnoreCase) && request.DeviceIndex is null or < 0)
            throw new ArgumentException("A non-negative DeviceIndex is required for a USB camera.", nameof(request));
    }

    private sealed record SourceMetadata(string Code = "", string? SecondaryUrl = null, int? DeviceIndex = null, bool Demo = false, int? DisplayOrder = null);
}
