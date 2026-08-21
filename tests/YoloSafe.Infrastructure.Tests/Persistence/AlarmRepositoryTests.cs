using YoloSafe.Core.Models;
using Xunit;
using YoloSafe.Infrastructure.Persistence;

namespace YoloSafe.Infrastructure.Tests.Persistence;

public sealed class AlarmRepositoryTests
{
    [Fact]
    public async Task GetAsync_ReturnsExactEvent_AndNullForUnknownId()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new AlarmRepository(fixture.Database);
        await SeedSourceAsync(fixture);
        var eventId = Guid.NewGuid();
        await repository.InsertAsync(Event("Helmet", AlarmDisposition.Unhandled, DateTimeOffset.UnixEpoch) with { EventId = eventId });

        var alarm = await repository.GetAsync(eventId);

        Assert.NotNull(alarm);
        Assert.Equal(eventId, alarm.EventId);
        Assert.Null(await repository.GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task SearchAndCount_UseIdenticalFilters_AndRespectPageBoundaries()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new AlarmRepository(fixture.Database);
        await SeedSourceAsync(fixture);
        var start = DateTimeOffset.Parse("2026-08-12T08:00:00+08:00");
        await repository.InsertAsync(Event("Phone", AlarmDisposition.Unhandled, start));
        await repository.InsertAsync(Event("Helmet", AlarmDisposition.Confirmed, start.AddMinutes(1)));
        await repository.InsertAsync(Event("Phone", AlarmDisposition.Confirmed, start.AddMinutes(2)));

        var filter = new AlarmFilter(ViolationType: "Phone", Disposition: AlarmDisposition.Confirmed);
        var page = await repository.SearchAsync(filter, page: 1, pageSize: 1);

        Assert.Single(page);
        Assert.Equal(1, await repository.CountAsync(filter));
        Assert.Empty(await repository.SearchAsync(filter, page: 2, pageSize: 1));
    }

    [Fact]
    public async Task SetDisposition_UpdatesEventAndWritesOperatorAudit()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new AlarmRepository(fixture.Database);
        await SeedSourceAsync(fixture);
        var eventId = Guid.NewGuid();
        await repository.InsertAsync(Event("Phone", AlarmDisposition.Unhandled, DateTimeOffset.UnixEpoch) with { EventId = eventId });

        await repository.SetDispositionAsync(eventId, AlarmDisposition.FalsePositive, "operator-7", DateTimeOffset.UnixEpoch.AddMinutes(1));

        var updated = Assert.Single(await repository.SearchAsync(new AlarmFilter(), page: 1, pageSize: 10));
        Assert.Equal(AlarmDisposition.FalsePositive, updated.Disposition);
        Assert.Equal("operator-7", updated.DispositionBy);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(1), updated.DisposedAt);
        var audit = Assert.Single(await new ConfigurationRepository(fixture.Database).GetAuditAsync());
        Assert.Equal($"alarm.{eventId:D}.disposition", audit.ConfigurationKey);
        Assert.Equal("Unhandled", audit.OldValue);
        Assert.Equal("FalsePositive", audit.NewValue);
    }

    [Fact]
    public async Task SetDisposition_WritesAuditsThatRemainMappableToTheirEvents()
    {
        await using var fixture = await PersistenceTestDatabase.CreateAsync();
        var repository = new AlarmRepository(fixture.Database);
        await SeedSourceAsync(fixture);
        var firstEventId = Guid.NewGuid();
        var secondEventId = Guid.NewGuid();
        await repository.InsertAsync(Event("Phone", AlarmDisposition.Unhandled, DateTimeOffset.UnixEpoch) with { EventId = firstEventId });
        await repository.InsertAsync(Event("Helmet", AlarmDisposition.Unhandled, DateTimeOffset.UnixEpoch.AddMinutes(1)) with { EventId = secondEventId });

        await repository.SetDispositionAsync(firstEventId, AlarmDisposition.Confirmed, "operator-1", DateTimeOffset.UnixEpoch.AddMinutes(2));
        await repository.SetDispositionAsync(secondEventId, AlarmDisposition.FalsePositive, "operator-2", DateTimeOffset.UnixEpoch.AddMinutes(3));

        var audits = await new ConfigurationRepository(fixture.Database).GetAuditAsync();
        Assert.Contains(audits, audit => audit.ConfigurationKey == $"alarm.{firstEventId:D}.disposition" && audit.NewValue == "Confirmed" && audit.ChangedBy == "operator-1");
        Assert.Contains(audits, audit => audit.ConfigurationKey == $"alarm.{secondEventId:D}.disposition" && audit.NewValue == "FalsePositive" && audit.ChangedBy == "operator-2");
    }

    private static AlarmEvent Event(string violationType, AlarmDisposition disposition, DateTimeOffset triggeredAt) => new(
        Guid.NewGuid(),
        "source-1",
        9,
        violationType,
        triggeredAt.AddSeconds(-2),
        triggeredAt,
        null,
        .92f,
        "{\"triggerSeconds\":2}",
        "{\"model\":\"safe\"}",
        "Snapshots/example.jpg",
        true,
        disposition);

    private static Task SeedSourceAsync(PersistenceTestDatabase fixture) =>
        new ConfigurationRepository(fixture.Database).SaveVideoSourceAsync(
            new YoloSafe.Core.Configuration.VideoSourceConfiguration(
                "source-1", "Camera", "Rtsp", "rtsp://camera/live", null, true, "{\"retry\":3}", DateTimeOffset.UnixEpoch));
}
