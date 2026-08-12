namespace YoloSafe.Core.Configuration;

/// <summary>Stored video-source settings. Credentials are encrypted before reaching this boundary.</summary>
public sealed record VideoSourceConfiguration(
    string VideoSourceId,
    string Name,
    string SourceType,
    string Address,
    string? EncryptedCredential,
    bool Enabled,
    string ReconnectOptionsJson,
    DateTimeOffset UpdatedAt);

/// <summary>One named, normalized polygon belonging to a video source.</summary>
public sealed record DetectionZoneConfiguration(
    Guid ZoneId,
    string VideoSourceId,
    string Name,
    string NormalizedPolygonJson,
    bool Enabled,
    DateTimeOffset UpdatedAt);

/// <summary>Metadata for a locally installed detection model package.</summary>
public sealed record ModelPackageConfiguration(
    Guid PackageId,
    string Purpose,
    string Name,
    string Version,
    string OnnxRelativePath,
    string LabelsJson,
    string Sha256,
    string License,
    string Source,
    bool IsActive,
    DateTimeOffset UpdatedAt)
{
    /// <summary>BaselineOnly packages are not approved for production use.</summary>
    public string ValidationStatus { get; init; } = "BaselineOnly";

    /// <summary>Canonical reviewed manifest, including decoder and tensor contracts.</summary>
    public string ManifestJson { get; init; } = "{}";

    /// <summary>Pending imports are never eligible for activation until reconciled to Ready.</summary>
    public string ImportState { get; init; } = "Ready";
}

/// <summary>Auditable configuration or operator action. Sensitive values are already redacted.</summary>
public sealed record ConfigurationChange(
    Guid ChangeId,
    string ConfigurationKey,
    string? OldValue,
    string? NewValue,
    string ChangedBy,
    DateTimeOffset ChangedAt);
