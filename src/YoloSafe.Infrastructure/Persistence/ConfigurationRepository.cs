using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;

namespace YoloSafe.Infrastructure.Persistence;

public sealed class ConfigurationRepository : IConfigurationRepository
{
    private const string RedactedValue = "***CHANGED***";
    private const string ModelColumns = "PackageId, Purpose, Name, Version, OnnxRelativePath, LabelsJson, Sha256, License, Source, IsActive, UpdatedAt, ValidationStatus, ManifestJson, ImportState";
    private static readonly JsonSerializerOptions SerializerOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly SqliteDatabase _database;

    public ConfigurationRepository(SqliteDatabase database) => _database = database ?? throw new ArgumentNullException(nameof(database));

    public async Task SaveVideoSourceAsync(VideoSourceConfiguration source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        Require(source.VideoSourceId, nameof(source.VideoSourceId));
        Require(source.Name, nameof(source.Name));
        Require(source.SourceType, nameof(source.SourceType));
        Require(source.Address, nameof(source.Address));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"INSERT INTO VideoSources (VideoSourceId, Name, SourceType, Address, EncryptedCredential, Enabled, ReconnectOptionsJson, UpdatedAt)
VALUES ($id, $name, $type, $address, $credential, $enabled, $reconnect, $updated)
ON CONFLICT(VideoSourceId) DO UPDATE SET Name = excluded.Name, SourceType = excluded.SourceType, Address = excluded.Address, EncryptedCredential = excluded.EncryptedCredential, Enabled = excluded.Enabled, ReconnectOptionsJson = excluded.ReconnectOptionsJson, UpdatedAt = excluded.UpdatedAt;";
        command.Parameters.AddWithValue("$id", source.VideoSourceId);
        command.Parameters.AddWithValue("$name", source.Name);
        command.Parameters.AddWithValue("$type", source.SourceType);
        command.Parameters.AddWithValue("$address", source.Address);
        command.Parameters.AddWithValue("$credential", (object?)source.EncryptedCredential ?? DBNull.Value);
        command.Parameters.AddWithValue("$enabled", source.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$reconnect", source.ReconnectOptionsJson);
        command.Parameters.AddWithValue("$updated", StoreTime(source.UpdatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<VideoSourceConfiguration>> GetVideoSourcesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT VideoSourceId, Name, SourceType, Address, EncryptedCredential, Enabled, ReconnectOptionsJson, UpdatedAt FROM VideoSources ORDER BY Name, VideoSourceId;";
        var sources = new List<VideoSourceConfiguration>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            sources.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetInt64(5) != 0, reader.GetString(6), ReadTime(reader.GetString(7))));
        return sources.AsReadOnly();
    }

    public Task<bool> DeleteVideoSourceAsync(string videoSourceId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default)
    {
        Require(videoSourceId, nameof(videoSourceId));
        return DeleteWithAuditAsync("VideoSources", "VideoSourceId", videoSourceId, $"video-source.{videoSourceId}.deleted", changedBy, changedAt, cancellationToken);
    }

    public async Task SaveZoneAsync(DetectionZoneConfiguration zone, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(zone);
        Require(zone.VideoSourceId, nameof(zone.VideoSourceId));
        Require(zone.Name, nameof(zone.Name));
        ValidateNormalizedPolygon(zone.NormalizedPolygonJson);
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"INSERT INTO DetectionZones (ZoneId, VideoSourceId, Name, NormalizedPolygonJson, Enabled, UpdatedAt)
VALUES ($id, $source, $name, $json, $enabled, $updated)
ON CONFLICT(ZoneId) DO UPDATE SET VideoSourceId = excluded.VideoSourceId, Name = excluded.Name, NormalizedPolygonJson = excluded.NormalizedPolygonJson, Enabled = excluded.Enabled, UpdatedAt = excluded.UpdatedAt;";
        command.Parameters.AddWithValue("$id", zone.ZoneId.ToString("D"));
        command.Parameters.AddWithValue("$source", zone.VideoSourceId);
        command.Parameters.AddWithValue("$name", zone.Name);
        command.Parameters.AddWithValue("$json", zone.NormalizedPolygonJson);
        command.Parameters.AddWithValue("$enabled", zone.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$updated", StoreTime(zone.UpdatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DetectionZoneConfiguration>> GetZonesAsync(string videoSourceId, CancellationToken cancellationToken = default)
    {
        Require(videoSourceId, nameof(videoSourceId));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ZoneId, VideoSourceId, Name, NormalizedPolygonJson, Enabled, UpdatedAt FROM DetectionZones WHERE VideoSourceId = $source ORDER BY Name, ZoneId;";
        command.Parameters.AddWithValue("$source", videoSourceId);
        var zones = new List<DetectionZoneConfiguration>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            zones.Add(new(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt64(4) != 0, ReadTime(reader.GetString(5))));
        return zones.AsReadOnly();
    }

    public Task<bool> DeleteDetectionZoneAsync(Guid zoneId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default) =>
        DeleteWithAuditAsync("DetectionZones", "ZoneId", zoneId.ToString("D"), $"detection-zone.{zoneId:D}.deleted", changedBy, changedAt, cancellationToken);

    public async Task SaveStrategyProfileAsync(StrategyProfile profile, DateTimeOffset updatedAt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"INSERT INTO StrategyProfiles (ViolationType, StrategyType, ConfigurationJson, Enabled, UpdatedAt)
VALUES ($violation, $strategy, $configuration, $enabled, $updated)
ON CONFLICT(ViolationType) DO UPDATE SET StrategyType = excluded.StrategyType, ConfigurationJson = excluded.ConfigurationJson, Enabled = excluded.Enabled, UpdatedAt = excluded.UpdatedAt;";
        command.Parameters.AddWithValue("$violation", profile.ViolationType);
        command.Parameters.AddWithValue("$strategy", profile.StrategyType);
        command.Parameters.AddWithValue("$configuration", JsonSerializer.Serialize(profile, SerializerOptions));
        command.Parameters.AddWithValue("$enabled", profile.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$updated", StoreTime(updatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StrategyProfile>> GetStrategyProfilesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ConfigurationJson FROM StrategyProfiles ORDER BY ViolationType;";
        var profiles = new List<StrategyProfile>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var profile = JsonSerializer.Deserialize<StrategyProfile>(reader.GetString(0), SerializerOptions)
                ?? throw new InvalidDataException("A strategy profile stored in SQLite could not be read.");
            profiles.Add(profile);
        }
        return profiles.AsReadOnly();
    }

    public Task<bool> DeleteStrategyProfileAsync(string violationType, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default)
    {
        Require(violationType, nameof(violationType));
        return DeleteWithAuditAsync("StrategyProfiles", "ViolationType", violationType, $"strategy-profile.{violationType}.deleted", changedBy, changedAt, cancellationToken);
    }

    public async Task SaveModelAsync(ModelPackageConfiguration model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        Require(model.Purpose, nameof(model.Purpose));
        Require(model.Name, nameof(model.Name));
        Require(model.Version, nameof(model.Version));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (model.IsActive)
        {
            await using var deactivate = connection.CreateCommand();
            deactivate.Transaction = transaction;
            deactivate.CommandText = "UPDATE ModelPackages SET IsActive = 0 WHERE Purpose = $purpose AND PackageId <> $id AND IsActive = 1;";
            deactivate.Parameters.AddWithValue("$purpose", model.Purpose);
            deactivate.Parameters.AddWithValue("$id", model.PackageId.ToString("D"));
            await deactivate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"INSERT INTO ModelPackages (PackageId, Purpose, Name, Version, OnnxRelativePath, LabelsJson, Sha256, License, Source, IsActive, UpdatedAt, ValidationStatus, ManifestJson, ImportState)
VALUES ($id, $purpose, $name, $version, $onnx, $labels, $sha, $license, $source, $active, $updated, $validationStatus, $manifestJson, $importState)
ON CONFLICT(PackageId) DO UPDATE SET Purpose = excluded.Purpose, Name = excluded.Name, Version = excluded.Version, OnnxRelativePath = excluded.OnnxRelativePath, LabelsJson = excluded.LabelsJson, Sha256 = excluded.Sha256, License = excluded.License, Source = excluded.Source, IsActive = excluded.IsActive, UpdatedAt = excluded.UpdatedAt, ValidationStatus = excluded.ValidationStatus, ManifestJson = excluded.ManifestJson, ImportState = excluded.ImportState;";
        AddModelParameters(command, model);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ModelPackageConfiguration?> GetActiveModelAsync(string purpose, CancellationToken cancellationToken = default)
    {
        Require(purpose, nameof(purpose));
        var models = await GetModelsAsync(purpose, activeOnly: true, cancellationToken).ConfigureAwait(false);
        return models.SingleOrDefault();
    }

    public async Task<ModelPackageConfiguration?> GetModelAsync(Guid packageId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ModelColumns} FROM ModelPackages WHERE PackageId = $id;";
        command.Parameters.AddWithValue("$id", packageId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? MapModel(reader) : null;
    }

    public async Task<IReadOnlyList<ModelPackageConfiguration>> GetModelsAsync(string purpose, bool activeOnly, CancellationToken cancellationToken = default)
    {
        Require(purpose, nameof(purpose));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ModelColumns} FROM ModelPackages WHERE Purpose = $purpose" + (activeOnly ? " AND IsActive = 1" : string.Empty) + " ORDER BY UpdatedAt DESC, PackageId DESC;";
        command.Parameters.AddWithValue("$purpose", purpose);
        var models = new List<ModelPackageConfiguration>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            models.Add(MapModel(reader));
        return models.AsReadOnly();
    }

    public async Task<IReadOnlyList<ModelPackageConfiguration>> GetModelsByImportStateAsync(string importState, CancellationToken cancellationToken = default)
    {
        Require(importState, nameof(importState));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ModelColumns} FROM ModelPackages WHERE ImportState = $state ORDER BY PackageId;";
        command.Parameters.AddWithValue("$state", importState);
        var models = new List<ModelPackageConfiguration>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            models.Add(MapModel(reader));
        return models.AsReadOnly();
    }

    public async Task<ModelPackageConfiguration> ActivateModelAsync(Guid packageId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default)
    {
        Require(changedBy, nameof(changedBy));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction(deferred: false);
        var target = await GetModelAsync(connection, transaction, packageId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Model package '{packageId:D}' is not registered.");
        if (!string.Equals(target.ImportState, "Ready", StringComparison.Ordinal))
            throw new InvalidOperationException("Only a fully reconciled Ready model package can be activated.");
        var previous = await GetActiveModelAsync(connection, transaction, target.Purpose, cancellationToken).ConfigureAwait(false);

        if (previous?.PackageId == packageId)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return target;
        }

        await using (var deactivate = connection.CreateCommand())
        {
            deactivate.Transaction = transaction;
            deactivate.CommandText = "UPDATE ModelPackages SET IsActive = 0 WHERE Purpose = $purpose AND IsActive = 1;";
            deactivate.Parameters.AddWithValue("$purpose", target.Purpose);
            await deactivate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var activate = connection.CreateCommand())
        {
            activate.Transaction = transaction;
            activate.CommandText = "UPDATE ModelPackages SET IsActive = 1, UpdatedAt = $updated WHERE PackageId = $id;";
            activate.Parameters.AddWithValue("$updated", StoreTime(changedAt));
            activate.Parameters.AddWithValue("$id", packageId.ToString("D"));
            await activate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await InsertAuditAsync(
            connection,
            transaction,
            $"model-package.{target.Purpose}.active",
            previous?.PackageId.ToString("D"),
            packageId.ToString("D"),
            changedBy,
            changedAt,
            sensitive: false,
            cancellationToken).ConfigureAwait(false);
        await InsertActivationHistoryAsync(connection, transaction, target.Purpose, previous?.PackageId, packageId, "Activate", changedBy, changedAt, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return target with { IsActive = true, UpdatedAt = changedAt };
    }

    public async Task<ModelPackageConfiguration?> RollbackModelAsync(
        string purpose,
        Guid expectedCurrentPackageId,
        Func<ModelPackageConfiguration, CancellationToken, Task> validateCandidateAsync,
        string changedBy,
        DateTimeOffset changedAt,
        CancellationToken cancellationToken = default)
    {
        Require(purpose, nameof(purpose));
        Require(changedBy, nameof(changedBy));
        ArgumentNullException.ThrowIfNull(validateCandidateAsync);
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = connection.BeginTransaction(deferred: false);
        var current = await GetActiveModelAsync(connection, transaction, purpose, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }
        if (current.PackageId != expectedCurrentPackageId)
            throw new InvalidOperationException("The active model changed before rollback acquired the transaction.");

        Guid? previousId;
        await using (var history = connection.CreateCommand())
        {
            history.Transaction = transaction;
            history.CommandText = @"SELECT PreviousPackageId FROM ModelActivationHistory
WHERE Purpose = $purpose AND NewPackageId = $current AND PreviousPackageId IS NOT NULL
ORDER BY Sequence DESC LIMIT 1;";
            history.Parameters.AddWithValue("$purpose", purpose);
            history.Parameters.AddWithValue("$current", current.PackageId.ToString("D"));
            var value = await history.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            previousId = value is string text && Guid.TryParse(text, out var parsed) ? parsed : null;
        }

        if (!previousId.HasValue)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        var previous = await GetModelAsync(connection, transaction, previousId.Value, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Activation history references a missing model package.");
        if (!string.Equals(previous.Purpose, purpose, StringComparison.Ordinal) || !string.Equals(previous.ImportState, "Ready", StringComparison.Ordinal))
            throw new InvalidDataException("Activation history references an ineligible model package.");

        await validateCandidateAsync(previous, cancellationToken).ConfigureAwait(false);

        await using (var deactivate = connection.CreateCommand())
        {
            deactivate.Transaction = transaction;
            deactivate.CommandText = "UPDATE ModelPackages SET IsActive = 0 WHERE PackageId = $current AND Purpose = $purpose AND IsActive = 1;";
            deactivate.Parameters.AddWithValue("$current", current.PackageId.ToString("D"));
            deactivate.Parameters.AddWithValue("$purpose", purpose);
            if (await deactivate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                throw new InvalidOperationException("The active model changed during rollback.");
        }

        await using (var activate = connection.CreateCommand())
        {
            activate.Transaction = transaction;
            activate.CommandText = "UPDATE ModelPackages SET IsActive = 1, UpdatedAt = $updated WHERE PackageId = $id AND ImportState = 'Ready';";
            activate.Parameters.AddWithValue("$updated", StoreTime(changedAt));
            activate.Parameters.AddWithValue("$id", previous.PackageId.ToString("D"));
            if (await activate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                throw new InvalidOperationException("The rollback target is no longer eligible.");
        }

        await InsertAuditAsync(connection, transaction, $"model-package.{purpose}.active", current.PackageId.ToString("D"), previous.PackageId.ToString("D"), changedBy, changedAt, false, cancellationToken).ConfigureAwait(false);
        await InsertActivationHistoryAsync(connection, transaction, purpose, current.PackageId, previous.PackageId, "Rollback", changedBy, changedAt, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return previous with { IsActive = true, UpdatedAt = changedAt };
    }

    public async Task SetModelImportStateAsync(Guid packageId, string expectedState, string newState, CancellationToken cancellationToken = default)
    {
        Require(expectedState, nameof(expectedState));
        Require(newState, nameof(newState));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE ModelPackages SET ImportState = $newState WHERE PackageId = $id AND ImportState = $expectedState;";
        command.Parameters.AddWithValue("$newState", newState);
        command.Parameters.AddWithValue("$id", packageId.ToString("D"));
        command.Parameters.AddWithValue("$expectedState", expectedState);
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            throw new InvalidOperationException("The model import state changed concurrently.");
    }

    public async Task DeleteModelRegistrationAsync(Guid packageId, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM ModelPackages WHERE PackageId = $id AND IsActive = 0;";
        command.Parameters.AddWithValue("$id", packageId.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> DeleteModelAsync(Guid packageId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default) =>
        DeleteWithAuditAsync("ModelPackages", "PackageId", packageId.ToString("D"), $"model-package.{packageId:D}.deleted", changedBy, changedAt, cancellationToken);

    public async Task RecordAuditAsync(string configurationKey, string? oldValue, string? newValue, string changedBy, DateTimeOffset changedAt, bool sensitive, CancellationToken cancellationToken = default)
    {
        Require(configurationKey, nameof(configurationKey));
        Require(changedBy, nameof(changedBy));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await InsertAuditAsync(connection, transaction, configurationKey, oldValue, newValue, changedBy, changedAt, sensitive, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ConfigurationChange>> GetAuditAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ChangeId, ConfigurationKey, OldValue, NewValue, ChangedBy, ChangedAt FROM ConfigurationChanges ORDER BY ChangedAt DESC, ChangeId DESC;";
        var changes = new List<ConfigurationChange>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            changes.Add(new(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4), ReadTime(reader.GetString(5))));
        return changes.AsReadOnly();
    }

    internal static async Task InsertAuditAsync(SqliteConnection connection, SqliteTransaction transaction, string configurationKey, string? oldValue, string? newValue, string changedBy, DateTimeOffset changedAt, bool sensitive, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO ConfigurationChanges (ChangeId, ConfigurationKey, OldValue, NewValue, ChangedBy, ChangedAt) VALUES ($id, $key, $old, $new, $by, $changed);";
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
        command.Parameters.AddWithValue("$key", configurationKey);
        command.Parameters.AddWithValue("$old", (object?)(sensitive ? RedactedValue : oldValue) ?? DBNull.Value);
        command.Parameters.AddWithValue("$new", (object?)(sensitive ? RedactedValue : newValue) ?? DBNull.Value);
        command.Parameters.AddWithValue("$by", changedBy);
        command.Parameters.AddWithValue("$changed", StoreTime(changedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> DeleteWithAuditAsync(string table, string idColumn, string id, string auditKey, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken)
    {
        Require(changedBy, nameof(changedBy));
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM {table} WHERE {idColumn} = $id;";
        command.Parameters.AddWithValue("$id", id);
        var deleted = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (deleted == 0)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        await InsertAuditAsync(connection, transaction, auditKey, "present", "deleted", changedBy, changedAt, sensitive: false, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static void AddModelParameters(SqliteCommand command, ModelPackageConfiguration model)
    {
        command.Parameters.AddWithValue("$id", model.PackageId.ToString("D"));
        command.Parameters.AddWithValue("$purpose", model.Purpose);
        command.Parameters.AddWithValue("$name", model.Name);
        command.Parameters.AddWithValue("$version", model.Version);
        command.Parameters.AddWithValue("$onnx", model.OnnxRelativePath);
        command.Parameters.AddWithValue("$labels", model.LabelsJson);
        command.Parameters.AddWithValue("$sha", model.Sha256);
        command.Parameters.AddWithValue("$license", model.License);
        command.Parameters.AddWithValue("$source", model.Source);
        command.Parameters.AddWithValue("$active", model.IsActive ? 1 : 0);
        command.Parameters.AddWithValue("$updated", StoreTime(model.UpdatedAt));
        command.Parameters.AddWithValue("$validationStatus", model.ValidationStatus);
        command.Parameters.AddWithValue("$manifestJson", model.ManifestJson);
        command.Parameters.AddWithValue("$importState", model.ImportState);
    }

    private static ModelPackageConfiguration MapModel(SqliteDataReader reader) =>
        new ModelPackageConfiguration(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8), reader.GetInt64(9) != 0, ReadTime(reader.GetString(10)))
        {
            ValidationStatus = reader.GetString(11),
            ManifestJson = reader.GetString(12),
            ImportState = reader.GetString(13)
        };

    private static async Task<ModelPackageConfiguration?> GetModelAsync(SqliteConnection connection, SqliteTransaction transaction, Guid packageId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {ModelColumns} FROM ModelPackages WHERE PackageId = $id;";
        command.Parameters.AddWithValue("$id", packageId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? MapModel(reader) : null;
    }

    private static async Task<ModelPackageConfiguration?> GetActiveModelAsync(SqliteConnection connection, SqliteTransaction transaction, string purpose, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {ModelColumns} FROM ModelPackages WHERE Purpose = $purpose AND IsActive = 1;";
        command.Parameters.AddWithValue("$purpose", purpose);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? MapModel(reader) : null;
    }

    private static async Task InsertActivationHistoryAsync(SqliteConnection connection, SqliteTransaction transaction, string purpose, Guid? previousPackageId, Guid newPackageId, string action, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"INSERT INTO ModelActivationHistory (Purpose, PreviousPackageId, NewPackageId, Action, ChangedBy, ChangedAt)
VALUES ($purpose, $previous, $new, $action, $by, $at);";
        command.Parameters.AddWithValue("$purpose", purpose);
        command.Parameters.AddWithValue("$previous", (object?)previousPackageId?.ToString("D") ?? DBNull.Value);
        command.Parameters.AddWithValue("$new", newPackageId.ToString("D"));
        command.Parameters.AddWithValue("$action", action);
        command.Parameters.AddWithValue("$by", changedBy);
        command.Parameters.AddWithValue("$at", StoreTime(changedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateNormalizedPolygon(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() < 3)
                throw new ArgumentException("A detection zone must contain at least three normalized points.", nameof(json));
            foreach (var point in document.RootElement.EnumerateArray())
            {
                if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2 || !point[0].TryGetDouble(out var x) || !point[1].TryGetDouble(out var y) || x is < 0 or > 1 || y is < 0 or > 1)
                    throw new ArgumentException("Every detection-zone point must be a normalized [x,y] pair.", nameof(json));
            }
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The detection zone must be valid JSON.", nameof(json), exception);
        }
    }

    private static string StoreTime(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset ReadTime(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static void Require(string? value, string name) => ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
}
