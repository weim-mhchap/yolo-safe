namespace YoloSafe.Server.Contracts;

public sealed record DetectionBoxDto(
    string Id,
    string Label,
    float Confidence,
    float X,
    float Y,
    float Width,
    float Height,
    string Severity);

public sealed record CameraViewDto(
    string Id,
    string Code,
    string Name,
    string Zone,
    string State,
    double PreviewFps,
    double InferenceFps,
    double LatencyMs,
    IReadOnlyList<DetectionBoxDto> Boxes,
    bool StreamAvailable,
    string StatusDetail,
    int DisplayOrder,
    IReadOnlyList<DetectionZoneDto> Zones);

public sealed record AlarmEventDto(
    string Id,
    string CameraId,
    string CameraName,
    string Type,
    string Title,
    float Confidence,
    double DurationSeconds,
    DateTimeOffset OccurredAt,
    string Status,
    string? SnapshotPath);

public sealed record SituationSnapshotDto(
    IReadOnlyList<CameraViewDto> Cameras,
    IReadOnlyList<AlarmEventDto> Alarms,
    int OnlineCount,
    int TodayAlarmCount,
    double AverageInferenceFps,
    double EndToEndLatencyMs,
    double GpuLoad,
    bool GpuAvailable,
    long GpuMemoryUsedMb,
    long GpuMemoryTotalMb,
    int InferenceQueueDepth,
    int InferenceQueueCapacity,
    long UptimeSeconds,
    string ServiceHealth,
    string ServiceHealthDetail);

public sealed record CameraConfigurationDto(
    string Id,
    string Code,
    string Name,
    string SourceType,
    string PrimaryUrl,
    string SecondaryUrl,
    int? DeviceIndex,
    bool Enabled,
    string RuntimeState,
    bool IsDemo,
    int DisplayOrder,
    DateTimeOffset UpdatedAt);

public sealed record SaveCameraRequest(
    string? Code,
    string Name,
    string SourceType,
    string? PrimaryUrl,
    string? SecondaryUrl,
    int? DeviceIndex,
    bool Enabled,
    int? DisplayOrder);

public sealed record DiscoveredCameraDto(int DeviceIndex, string Name);

public sealed record ZonePointDto(float X, float Y);

public sealed record DetectionZoneDto(
    Guid Id,
    string CameraId,
    string Name,
    bool Enabled,
    IReadOnlyList<ZonePointDto> Points,
    IReadOnlyList<string> StrategyTypes,
    string StrokeColor,
    string StrokeStyle,
    DateTimeOffset UpdatedAt);

public sealed record SaveDetectionZoneRequest(
    string Name,
    bool Enabled,
    IReadOnlyList<ZonePointDto> Points,
    IReadOnlyList<string> StrategyTypes,
    string StrokeColor,
    string StrokeStyle);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public sealed record SetDispositionRequest(string Disposition, string DisposedBy);

public sealed record WebRtcOfferRequest(string Type, string Sdp);

public sealed record StreamFrameMetadataDto(
    string Type,
    long FrameId,
    DateTimeOffset CapturedAt,
    int Width,
    int Height,
    IReadOnlyList<DetectionBoxDto> Boxes,
    double PreviewFps,
    double InferenceFps,
    double LatencyMs,
    long DroppedFrames);

public sealed record LoginRequest(string Username, string Password);

public sealed record AuthenticatedUserDto(
    Guid Id,
    string Username,
    string DisplayName,
    string Role,
    IReadOnlyList<string> Permissions);

public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt, AuthenticatedUserDto User);

public sealed record UserAccountDto(
    Guid Id,
    string Username,
    string DisplayName,
    string Role,
    bool Enabled,
    DateTimeOffset? LastLoginAt,
    DateTimeOffset CreatedAt);

public sealed record SaveUserAccountRequest(
    string Username,
    string DisplayName,
    string Role,
    bool Enabled,
    string? Password);
public sealed record UpdateUserAccountRequest(string Username, string DisplayName, string Role);
public sealed record SetUserEnabledRequest(bool Enabled);
public sealed record ResetUserPasswordRequest(string Password);

public sealed record RoleDto(string Key, string Name, string Description, bool IsSystem, IReadOnlyList<string> Permissions);
public sealed record SaveRoleRequest(string Name, string Description, IReadOnlyList<string> Permissions);
public sealed record UpdateRoleRequest(string Name, string Description);
public sealed record UpdateRolePermissionsRequest(IReadOnlyList<string> Permissions);
public sealed record PermissionDefinitionDto(string Key, string Group, string Name, string Description);
public sealed record SetCameraEnabledRequest(bool Enabled);
public sealed record SetCameraDisplayOrderRequest(int DisplayOrder);
