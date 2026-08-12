using YoloSafe.Core.Configuration;
using YoloSafe.Core.Models;
using YoloSafe.Infrastructure.Persistence;
using YoloSafe.Infrastructure.Storage;
using YoloSafe.Infrastructure.Tests.Persistence;

namespace YoloSafe.Infrastructure.Tests.Storage;

public sealed class RetentionServiceTests
{
    [Fact]
    public async Task RunOnceAsync_RemovesOnlyAlarmsOlderThanNinetyDaysAndTheirSnapshots()
    {
        await using var database = await PersistenceTestDatabase.CreateAsync();
        var dataRoot = Path.Combine(Path.GetTempPath(), "YoloSafeTests", Guid.NewGuid().ToString("N"));
        try
        {
            var configurations = new ConfigurationRepository(database.Database);
            await configurations.SaveVideoSourceAsync(new VideoSourceConfiguration(
                "line-1", "Line 1", "File", "test.mp4", null, true, "{}", DateTimeOffset.UtcNow));
            var alarms = new AlarmRepository(database.Database);
            var oldPath = "Snapshots/2026/01/01/old.jpg";
            var recentPath = "Snapshots/2026/08/01/recent.jpg";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dataRoot, oldPath.Replace('/', Path.DirectorySeparatorChar)))!);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dataRoot, recentPath.Replace('/', Path.DirectorySeparatorChar)))!);
            await File.WriteAllBytesAsync(Path.Combine(dataRoot, oldPath.Replace('/', Path.DirectorySeparatorChar)), [1]);
            var oldInferencePath = SnapshotPathConvention.GetInferencePath(
                Path.Combine(dataRoot, oldPath.Replace('/', Path.DirectorySeparatorChar)));
            await File.WriteAllBytesAsync(oldInferencePath, [3]);
            await File.WriteAllBytesAsync(Path.Combine(dataRoot, recentPath.Replace('/', Path.DirectorySeparatorChar)), [2]);
            var now = new DateTimeOffset(2026, 8, 12, 0, 0, 0, TimeSpan.Zero);
            await alarms.InsertAsync(CreateAlarm(now.AddDays(-91), oldPath));
            await alarms.InsertAsync(CreateAlarm(now.AddDays(-89), recentPath));

            var report = await new RetentionService(database.Database, dataRoot).RunOnceAsync(now, 90);

            Assert.Equal(1, report.DeletedAlarms);
            Assert.False(File.Exists(Path.Combine(dataRoot, oldPath.Replace('/', Path.DirectorySeparatorChar))));
            Assert.False(File.Exists(oldInferencePath));
            Assert.True(File.Exists(Path.Combine(dataRoot, recentPath.Replace('/', Path.DirectorySeparatorChar))));
            Assert.Equal(2, report.DeletedFiles);
            Assert.Equal(1, await alarms.CountAsync(new AlarmFilter()));
        }
        finally
        {
            if (Directory.Exists(dataRoot)) Directory.Delete(dataRoot, true);
        }
    }

    private static AlarmEvent CreateAlarm(DateTimeOffset triggeredAt, string path) => new(
        Guid.NewGuid(), "line-1", 1, "Phone", triggeredAt.AddSeconds(-2), triggeredAt, null, .9f,
        "{}", "{}", path, true);
}
