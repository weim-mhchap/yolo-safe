using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;
using YoloSafe.Server.Contracts;
using YoloSafe.Server.Runtime;

namespace YoloSafe.Server.Services;

public sealed class SituationService(
    CameraConfigurationService cameraService,
    CameraRuntimeManager runtimeManager,
    SystemMetricsService systemMetrics,
    IConfigurationRepository configurationRepository,
    IAlarmRepository alarmRepository,
    TimeProvider timeProvider)
{
    public async Task<SituationSnapshotDto> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        var cameraConfigs = await cameraService.GetAllAsync(cancellationToken);
        var alarms = await alarmRepository.SearchAsync(new AlarmFilter(), 1, 20, cancellationToken);
        var cameraNames = cameraConfigs.ToDictionary(camera => camera.Id, camera => camera.Name, StringComparer.OrdinalIgnoreCase);
        var cameras = await Task.WhenAll(cameraConfigs.Where(camera => camera.Enabled).Select(async camera =>
        {
            var runtime = runtimeManager.GetSnapshot(camera);
            var zones = (await configurationRepository.GetZonesAsync(camera.Id, cancellationToken))
                .Where(zone => zone.Enabled).Select(DetectionZoneService.Map).ToArray();
            return new CameraViewDto(
                camera.Id, camera.Code, camera.Name, camera.SourceType == "usb" ? "本机 USB 摄像头" : "网络视频源",
                runtime.State, runtime.PreviewFps, runtime.InferenceFps, runtime.LatencyMs, runtime.Boxes,
                !camera.IsDemo, runtime.Detail, camera.DisplayOrder, zones);
        }));
        cameras = cameras.OrderBy(camera => camera.State is "online" or "alarm" ? 0 : 1)
          .ThenBy(camera => camera.DisplayOrder)
          .ToArray();
        var alarmDtos = alarms.Select(alarm => MapAlarm(alarm, cameraNames, timeProvider.GetUtcNow())).ToArray();
        var now = timeProvider.GetLocalNow();
        var todayStart = new DateTimeOffset(now.Date, now.Offset);
        var todayCount = await alarmRepository.CountAsync(new AlarmFilter(TriggeredFrom: todayStart), cancellationToken);
        var gpu = await systemMetrics.GetGpuMetricsAsync(cancellationToken);
        var queue = runtimeManager.GetInferenceQueueSnapshot();
        var offlineCount = cameras.Count(camera => camera.State == "offline");
        var serviceHealth = cameras.Length > 0 && offlineCount == cameras.Length ? "unavailable"
            : offlineCount > 0 ? "degraded"
            : "healthy";
        var serviceHealthDetail = serviceHealth switch
        {
            "unavailable" => "所有已启用摄像头均离线",
            "degraded" => $"{offlineCount} 路摄像头离线",
            _ => cameras.Length == 0 ? "服务正常，暂无已启用摄像头" : "视频采集与监控服务运行正常"
        };
        return new SituationSnapshotDto(
            cameras,
            alarmDtos,
            cameras.Count(camera => camera.State is "online" or "alarm"),
            todayCount,
            cameras.Length == 0 ? 0 : cameras.Average(camera => camera.InferenceFps),
            cameras.Length == 0 ? 0 : cameras.Average(camera => camera.LatencyMs),
            gpu.LoadPercent,
            gpu.Available,
            gpu.MemoryUsedMb,
            gpu.MemoryTotalMb,
            queue.Depth,
            queue.Capacity,
            systemMetrics.UptimeSeconds,
            serviceHealth,
            serviceHealthDetail);
    }

    public static AlarmEventDto MapAlarm(AlarmEvent alarm, IReadOnlyDictionary<string, string> cameraNames, DateTimeOffset now)
    {
        var type = alarm.ViolationType.Equals("Phone", StringComparison.OrdinalIgnoreCase) ? "Phone" : "Helmet";
        var title = type == "Phone" ? "行走使用手机" : "未佩戴安全帽";
        var status = alarm.Disposition switch
        {
            AlarmDisposition.Confirmed => "confirmed",
            AlarmDisposition.FalsePositive => "false-positive",
            _ => "pending"
        };
        return new AlarmEventDto(
            alarm.EventId.ToString("D"), alarm.VideoSourceId,
            cameraNames.GetValueOrDefault(alarm.VideoSourceId, alarm.VideoSourceId),
            type, title, alarm.MaximumConfidence,
            Math.Max(0, ((alarm.EndedAt ?? now) - alarm.TriggeredAt).TotalSeconds),
            alarm.TriggeredAt, status, alarm.SnapshotRelativePath);
    }
}
