using YoloSafe.Core.Configuration;

namespace YoloSafe.Core.Abstractions;

public interface IConfigurationRepository
{
    Task SaveVideoSourceAsync(VideoSourceConfiguration source, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VideoSourceConfiguration>> GetVideoSourcesAsync(CancellationToken cancellationToken = default);

    Task<bool> DeleteVideoSourceAsync(string videoSourceId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default);

    Task SaveZoneAsync(DetectionZoneConfiguration zone, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DetectionZoneConfiguration>> GetZonesAsync(string videoSourceId, CancellationToken cancellationToken = default);

    Task<bool> DeleteDetectionZoneAsync(Guid zoneId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default);

    Task SaveStrategyProfileAsync(StrategyProfile profile, DateTimeOffset updatedAt, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StrategyProfile>> GetStrategyProfilesAsync(CancellationToken cancellationToken = default);

    Task<bool> DeleteStrategyProfileAsync(string violationType, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default);

    Task SaveModelAsync(ModelPackageConfiguration model, CancellationToken cancellationToken = default);

    Task<ModelPackageConfiguration?> GetActiveModelAsync(string purpose, CancellationToken cancellationToken = default);

    Task<ModelPackageConfiguration?> GetModelAsync(Guid packageId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ModelPackageConfiguration>> GetModelsAsync(string purpose, bool activeOnly, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ModelPackageConfiguration>> GetModelsByImportStateAsync(string importState, CancellationToken cancellationToken = default);

    Task<ModelPackageConfiguration> ActivateModelAsync(Guid packageId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default);

    Task<ModelPackageConfiguration?> RollbackModelAsync(
        string purpose,
        Guid expectedCurrentPackageId,
        Func<ModelPackageConfiguration, CancellationToken, Task> validateCandidateAsync,
        string changedBy,
        DateTimeOffset changedAt,
        CancellationToken cancellationToken = default);

    Task SetModelImportStateAsync(Guid packageId, string expectedState, string newState, CancellationToken cancellationToken = default);

    Task DeleteModelRegistrationAsync(Guid packageId, CancellationToken cancellationToken = default);

    Task<bool> DeleteModelAsync(Guid packageId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default);

    Task RecordAuditAsync(string configurationKey, string? oldValue, string? newValue, string changedBy, DateTimeOffset changedAt, bool sensitive, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ConfigurationChange>> GetAuditAsync(CancellationToken cancellationToken = default);
}
