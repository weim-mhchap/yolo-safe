using Microsoft.Data.Sqlite;
using YoloSafe.Core.Configuration;
using YoloSafe.Core.Models;
using Xunit;
using YoloSafe.Infrastructure.Persistence;

namespace YoloSafe.Infrastructure.Tests.Persistence;

public sealed class ConfigurationRepositoryTests
{
    [Fact]
    public async Task SaveModelAsync_LeavesOnlyOneActiveModelForPurpose()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        await repository.SaveModelAsync(Model("person-phone", "1.0", active: true));
        await repository.SaveModelAsync(Model("person-phone", "2.0", active: true));

        var active = await repository.GetActiveModelAsync("person-phone");
        Assert.NotNull(active);
        Assert.Equal("2.0", active.Version);
        Assert.Single(await repository.GetModelsAsync("person-phone", activeOnly: true));
    }

    [Fact]
    public async Task SaveZoneAndSensitiveConfigurationChange_PreservesNormalizedJsonAndRedactsValues()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        await repository.SaveVideoSourceAsync(new VideoSourceConfiguration("source-1", "Camera", "Rtsp", "rtsp://camera/live", null, true, "{\"retry\":3}", DateTimeOffset.UnixEpoch));
        await repository.SaveZoneAsync(new DetectionZoneConfiguration(Guid.NewGuid(), "source-1", "Line A", "[[0.1,0.2],[0.9,0.2],[0.5,0.8]]", true, DateTimeOffset.UnixEpoch, "[\"Phone\"]", "#FF9C45", "DashDot"));
        await repository.RecordAuditAsync("video-source.password", "plain-old", "plain-new", "operator-7", DateTimeOffset.UnixEpoch, sensitive: true);

        var zone = Assert.Single(await repository.GetZonesAsync("source-1"));
        Assert.Equal("[[0.1,0.2],[0.9,0.2],[0.5,0.8]]", zone.NormalizedPolygonJson);
        Assert.Equal("[\"Phone\"]", zone.StrategyTypesJson);
        Assert.Equal("#FF9C45", zone.StrokeColor);
        Assert.Equal("DashDot", zone.StrokeStyle);
        var audit = Assert.Single(await repository.GetAuditAsync());
        Assert.Equal("***CHANGED***", audit.OldValue);
        Assert.Equal("***CHANGED***", audit.NewValue);
    }

    [Fact]
    public async Task DeleteDetectionZoneAsync_DeletesExistingZoneAndReturnsFalseForMissingId()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        await repository.SaveVideoSourceAsync(Source("source-1"));
        var zoneId = Guid.NewGuid();
        await repository.SaveZoneAsync(new DetectionZoneConfiguration(zoneId, "source-1", "Line A", "[[0.1,0.2],[0.9,0.2],[0.5,0.8]]", true, DateTimeOffset.UnixEpoch));

        Assert.True(await repository.DeleteDetectionZoneAsync(zoneId, "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(1)));
        Assert.Empty(await repository.GetZonesAsync("source-1"));
        Assert.False(await repository.DeleteDetectionZoneAsync(Guid.NewGuid(), "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(2)));
    }

    [Fact]
    public async Task DeleteStrategyProfileAsync_DeletesExistingProfileAndReturnsFalseForMissingType()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        await repository.SaveStrategyProfileAsync(StrategyProfile.PhoneDefaults(), DateTimeOffset.UnixEpoch);

        Assert.True(await repository.DeleteStrategyProfileAsync("Phone", "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(1)));
        Assert.Empty(await repository.GetStrategyProfilesAsync());
        Assert.False(await repository.DeleteStrategyProfileAsync("Helmet", "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(2)));
    }

    [Fact]
    public async Task DeleteModelAsync_DeletesExistingPackageAndReturnsFalseForMissingId()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        var model = Model("person-phone", "1.0", active: true);
        await repository.SaveModelAsync(model);

        Assert.True(await repository.DeleteModelAsync(model.PackageId, "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(1)));
        Assert.Empty(await repository.GetModelsAsync("person-phone", activeOnly: false));
        Assert.False(await repository.DeleteModelAsync(Guid.NewGuid(), "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(2)));
    }

    [Fact]
    public async Task DeleteVideoSourceAsync_DeletesSourceAndCascadesItsZones_OrReturnsFalseWhenMissing()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        await repository.SaveVideoSourceAsync(Source("source-1"));
        await repository.SaveZoneAsync(new DetectionZoneConfiguration(Guid.NewGuid(), "source-1", "Line A", "[[0.1,0.2],[0.9,0.2],[0.5,0.8]]", true, DateTimeOffset.UnixEpoch));

        Assert.True(await repository.DeleteVideoSourceAsync("source-1", "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(1)));
        Assert.Empty(await repository.GetVideoSourcesAsync());
        Assert.Empty(await repository.GetZonesAsync("source-1"));
        Assert.False(await repository.DeleteVideoSourceAsync("source-1", "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(2)));
    }

    [Fact]
    public async Task DeleteVideoSourceAsync_WithReferencedAlarm_ThrowsForeignKeyErrorAndLeavesSourceAndZoneIntact()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new ConfigurationRepository(fixture.Database);
        await repository.SaveVideoSourceAsync(Source("source-1"));
        await repository.SaveZoneAsync(new DetectionZoneConfiguration(Guid.NewGuid(), "source-1", "Line A", "[[0.1,0.2],[0.9,0.2],[0.5,0.8]]", true, DateTimeOffset.UnixEpoch));
        await new AlarmRepository(fixture.Database).InsertAsync(Alarm("source-1"));

        await Assert.ThrowsAsync<SqliteException>(() => repository.DeleteVideoSourceAsync("source-1", "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(1)));

        Assert.Single(await repository.GetVideoSourcesAsync());
        Assert.Single(await repository.GetZonesAsync("source-1"));
    }

    private static ModelPackageConfiguration Model(string purpose, string version, bool active) => new(
        Guid.NewGuid(), purpose, "Safety model", version, "models/model.onnx", "[\"person\"]", "ABC123", "MIT", "internal", active, DateTimeOffset.UnixEpoch);

    private static VideoSourceConfiguration Source(string sourceId) =>
        new(sourceId, "Camera", "Rtsp", "rtsp://camera/live", null, true, "{\"retry\":3}", DateTimeOffset.UnixEpoch);

    private static AlarmEvent Alarm(string sourceId) => new(
        Guid.NewGuid(), sourceId, 9, "Phone", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, .9f,
        "{}", "{}", null, true, AlarmDisposition.Unhandled);
}
