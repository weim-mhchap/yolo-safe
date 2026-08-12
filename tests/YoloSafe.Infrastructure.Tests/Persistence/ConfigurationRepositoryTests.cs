using YoloSafe.Core.Configuration;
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
        await repository.SaveZoneAsync(new DetectionZoneConfiguration(Guid.NewGuid(), "source-1", "Line A", "[[0.1,0.2],[0.9,0.2],[0.5,0.8]]", true, DateTimeOffset.UnixEpoch));
        await repository.RecordAuditAsync("video-source.password", "plain-old", "plain-new", "operator-7", DateTimeOffset.UnixEpoch, sensitive: true);

        var zone = Assert.Single(await repository.GetZonesAsync("source-1"));
        Assert.Equal("[[0.1,0.2],[0.9,0.2],[0.5,0.8]]", zone.NormalizedPolygonJson);
        var audit = Assert.Single(await repository.GetAuditAsync());
        Assert.Equal("***CHANGED***", audit.OldValue);
        Assert.Equal("***CHANGED***", audit.NewValue);
    }

    private static ModelPackageConfiguration Model(string purpose, string version, bool active) => new(
        Guid.NewGuid(), purpose, "Safety model", version, "models/model.onnx", "[\"person\"]", "ABC123", "MIT", "internal", active, DateTimeOffset.UnixEpoch);
}
