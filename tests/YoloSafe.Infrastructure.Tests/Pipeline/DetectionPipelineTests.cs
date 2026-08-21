using System.Threading.Channels;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;
using YoloSafe.Core.Services;
using YoloSafe.Core.Strategies;
using YoloSafe.Infrastructure.Alerts;
using YoloSafe.Infrastructure.Inference;
using YoloSafe.Infrastructure.Pipeline;
using YoloSafe.Infrastructure.Persistence;
using YoloSafe.Infrastructure.Storage;
using YoloSafe.Infrastructure.Tests.Persistence;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Tests.Pipeline;

public sealed class DetectionPipelineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 8, 12, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SustainedPhoneEvidence_RunsModelsSequentiallyAndPersistsOneAlarm()
    {
        var callOrder = new List<string>();
        var source = new FakeVideoSource();
        var phone = new FakeModel("PersonPhone", callOrder, Person(), Phone());
        var helmet = new FakeModel("SafetyHelmet", callOrder);
        var repository = new FakeAlarmRepository();
        var snapshots = new FakeSnapshotStore();
        var sound = new FakeAlarmSink();
        await using var pipeline = CreatePipeline(source, phone, helmet, repository, snapshots, sound);
        var alarms = new List<PipelineAlarm>();
        pipeline.AlarmRaised += alarms.Add;

        await pipeline.StartAsync();
        for (var second = 0; second < 4; second++)
        {
            await source.WriteAsync(Frame(second + 1, T0.AddSeconds(second)));
            await WaitUntilAsync(() => pipeline.Metrics.ProcessedFrames >= second + 1);
        }
        source.Complete();
        await pipeline.Completion.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(["PersonPhone", "SafetyHelmet", "PersonPhone", "SafetyHelmet", "PersonPhone", "SafetyHelmet", "PersonPhone", "SafetyHelmet"], callOrder);
        Assert.Single(repository.Inserted);
        Assert.Single(snapshots.SavedEventIds);
        Assert.Single(sound.Published);
        Assert.Single(alarms);
        Assert.Contains("PersonPhone", repository.Inserted[0].ModelManifestSnapshot);
        Assert.Contains("sha-phone", repository.Inserted[0].ModelManifestSnapshot);
    }

    [Fact]
    public async Task UnknownEvidence_NeverBecomesViolation()
    {
        var source = new FakeVideoSource();
        var repository = new FakeAlarmRepository();
        await using var pipeline = CreatePipeline(
            source,
            new FakeModel("PersonPhone", [], Person()),
            new FakeModel("SafetyHelmet", []),
            repository,
            new FakeSnapshotStore(),
            new FakeAlarmSink(),
            phoneStrategy: new AlwaysUnknownStrategy());

        await pipeline.StartAsync();
        for (var second = 0; second < 5; second++)
        {
            await source.WriteAsync(Frame(second + 1, T0.AddSeconds(second)));
            await WaitUntilAsync(() => pipeline.Metrics.ProcessedFrames >= second + 1);
        }
        source.Complete();
        await pipeline.Completion.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(repository.Inserted);
    }

    [Fact]
    public async Task ExpiredTrackIds_AreExpiredInAlarmStateMachineEveryProcessedFrame()
    {
        var source = new FakeVideoSource();
        var repository = new FakeAlarmRepository();
        var tracker = new SequenceTracker(expireOnUpdate: 3);
        await using var pipeline = CreatePipeline(
            source,
            new FakeModel("PersonPhone", [], Person(), Phone()),
            new FakeModel("SafetyHelmet", []),
            repository,
            new FakeSnapshotStore(),
            new FakeAlarmSink(),
            tracker);

        await pipeline.StartAsync();
        for (var second = 0; second < 4; second++)
        {
            await source.WriteAsync(Frame(second + 1, T0.AddSeconds(second)));
            await WaitUntilAsync(() => pipeline.Metrics.ProcessedFrames >= second + 1);
        }
        source.Complete();
        await pipeline.Completion.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(repository.Inserted);
    }

    [Fact]
    public async Task TrackerExpiry_ClosesPersistedActiveAlarm()
    {
        var source = new FakeVideoSource();
        var repository = new FakeAlarmRepository();
        var tracker = new SequenceTracker(expireOnUpdate: 4);
        await using var pipeline = CreatePipeline(
            source,
            new FakeModel("PersonPhone", [], Person(), Phone()),
            new FakeModel("SafetyHelmet", []),
            repository,
            new FakeSnapshotStore(),
            new FakeAlarmSink(),
            tracker);

        await pipeline.StartAsync();
        for (var second = 0; second < 4; second++)
        {
            await source.WriteAsync(Frame(second + 1, T0.AddSeconds(second)));
            await WaitUntilAsync(() => pipeline.Metrics.ProcessedFrames >= second + 1);
        }
        source.Complete();
        await pipeline.Completion.WaitAsync(TimeSpan.FromSeconds(2));

        var inserted = Assert.Single(repository.Inserted);
        var ended = Assert.Single(repository.Ended);
        Assert.Equal(inserted.EventId, ended.EventId);
        Assert.Equal(T0.AddSeconds(3), ended.EndedAt);
    }

    [Fact]
    public async Task StreamDisconnect_ClosesPersistedActiveAlarm()
    {
        var source = new FakeVideoSource();
        var repository = new FakeAlarmRepository();
        var clock = new FakeClock(T0);
        await using var pipeline = CreatePipeline(
            source,
            new FakeModel("PersonPhone", [], Person(), Phone()),
            new FakeModel("SafetyHelmet", []),
            repository,
            new FakeSnapshotStore(),
            new FakeAlarmSink(),
            clock: clock);

        await pipeline.StartAsync();
        for (var second = 0; second < 3; second++)
        {
            await source.WriteAsync(Frame(second + 1, T0.AddSeconds(second)));
            await WaitUntilAsync(() => pipeline.Metrics.ProcessedFrames >= second + 1);
        }
        clock.UtcNow = T0.AddSeconds(3);
        source.Disconnect();
        await WaitUntilAsync(() => repository.Ended.Count == 1);

        var inserted = Assert.Single(repository.Inserted);
        var ended = Assert.Single(repository.Ended);
        Assert.Equal(inserted.EventId, ended.EventId);
        Assert.Equal(T0.AddSeconds(3), ended.EndedAt);
    }

    [Theory]
    [InlineData("Snapshot")]
    [InlineData("Insert")]
    public async Task DisconnectDuringStartedPersistence_ClosesSqliteAlarmAndClearsActiveMap(string blockedBoundary)
    {
        await using var database = await PersistenceTestDatabase.CreateAsync();
        await new ConfigurationRepository(database.Database).SaveVideoSourceAsync(new VideoSourceConfiguration(
            "line-1", "Line 1", "File", "test.mp4", null, true, "{}", T0));
        var realRepository = new AlarmRepository(database.Database);
        var boundary = new BlockingBoundary();
        IAlarmRepository repository = blockedBoundary == "Insert"
            ? new BlockingInsertRepository(realRepository, boundary)
            : realRepository;
        ISnapshotStore snapshots = blockedBoundary == "Snapshot"
            ? new BlockingSnapshotStore(boundary)
            : new FakeSnapshotStore();
        var source = new FakeVideoSource();
        var clock = new FakeClock(T0);
        await using var pipeline = CreatePipeline(
            source,
            new FakeModel("PersonPhone", [], Person(), Phone()),
            new FakeModel("SafetyHelmet", []),
            repository,
            snapshots,
            new FakeAlarmSink(),
            clock: clock);

        await pipeline.StartAsync();
        for (var second = 0; second < 2; second++)
        {
            await source.WriteAsync(Frame(second + 1, T0.AddSeconds(second)));
            await WaitUntilAsync(() => pipeline.Metrics.ProcessedFrames >= second + 1);
        }
        await source.WriteAsync(Frame(3, T0.AddSeconds(2)));
        await boundary.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        clock.UtcNow = T0.AddSeconds(3);
        source.Disconnect();
        boundary.Release();

        await WaitUntilAsync(async () =>
        {
            var events = await realRepository.SearchAsync(new AlarmFilter(), 1, 10);
            return events.Count == 1 && events[0].EndedAt is not null;
        });
        var persisted = Assert.Single(await realRepository.SearchAsync(new AlarmFilter(), 1, 10));
        Assert.Equal(T0.AddSeconds(3), persisted.EndedAt);
        Assert.Equal(0, GetActiveAlarmCount(pipeline));
    }

    [Fact]
    public async Task DisconnectAfterStartedGenerationButBeforeApply_ClosesSqliteAlarmAndClearsActiveMap()
    {
        await using var database = await PersistenceTestDatabase.CreateAsync();
        await new ConfigurationRepository(database.Database).SaveVideoSourceAsync(new VideoSourceConfiguration(
            "line-1", "Line 1", "File", "test.mp4", null, true, "{}", T0));
        var repository = new AlarmRepository(database.Database);
        var source = new FakeVideoSource();
        var clock = new FakeClock(T0);
        var checkpoint = new BlockingTransitionObserver();
        await using var pipeline = CreatePipeline(
            source,
            new FakeModel("PersonPhone", [], Person(), Phone()),
            new FakeModel("SafetyHelmet", []),
            repository,
            new FakeSnapshotStore(),
            new FakeAlarmSink(),
            clock: clock,
            transitionCreatedObserver: checkpoint.Observe);

        await pipeline.StartAsync();
        for (var second = 0; second < 2; second++)
        {
            await source.WriteAsync(Frame(second + 1, T0.AddSeconds(second)));
            await WaitUntilAsync(() => pipeline.Metrics.ProcessedFrames >= second + 1);
        }
        await source.WriteAsync(Frame(3, T0.AddSeconds(2)));
        await checkpoint.Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        clock.UtcNow = T0.AddSeconds(3);
        source.Disconnect();
        checkpoint.Release();

        await WaitUntilAsync(async () =>
        {
            var events = await repository.SearchAsync(new AlarmFilter(), 1, 10);
            return events.Count == 1 && events[0].EndedAt is not null;
        });
        var persisted = Assert.Single(await repository.SearchAsync(new AlarmFilter(), 1, 10));
        Assert.Equal(T0.AddSeconds(3), persisted.EndedAt);
        Assert.Equal(0, GetActiveAlarmCount(pipeline));
    }

    [Fact]
    public async Task StaleInferenceResult_DoesNotPublishOverlayButUpdatesMetrics()
    {
        var source = new FakeVideoSource();
        var clock = new FakeClock(T0.AddSeconds(10));
        await using var pipeline = CreatePipeline(
            source,
            new FakeModel("PersonPhone", [], Person()),
            new FakeModel("SafetyHelmet", []),
            new FakeAlarmRepository(),
            new FakeSnapshotStore(),
            new FakeAlarmSink(),
            clock: clock,
            overlayFreshness: TimeSpan.FromSeconds(1));
        var overlays = new List<PipelineOverlay>();
        pipeline.OverlayAvailable += overlays.Add;

        await pipeline.StartAsync();
        await source.WriteAsync(Frame(1, T0));
        source.Complete();
        await pipeline.Completion.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Empty(overlays);
        Assert.Equal(1, pipeline.Metrics.ProcessedFrames);
        Assert.True(pipeline.Metrics.EndToEndAge >= TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task OverlappingSameLabelFromTwoModels_PublishesOnlyHigherConfidenceBox()
    {
        var source = new FakeVideoSource();
        var primaryPerson = new Detection("person", .81f, new NormalizedRect(.1f, .1f, .7f, .8f));
        var secondaryPerson = new Detection("person", .94f, new NormalizedRect(.11f, .11f, .68f, .78f));
        await using var pipeline = CreatePipeline(
            source,
            new FakeModel("PersonPhone", [], primaryPerson),
            new FakeModel("SafetyHelmet", [], secondaryPerson),
            new FakeAlarmRepository(),
            new FakeSnapshotStore(),
            new FakeAlarmSink());
        var overlays = new List<PipelineOverlay>();
        pipeline.OverlayAvailable += overlays.Add;

        await pipeline.StartAsync();
        await source.WriteAsync(Frame(1, T0));
        source.Complete();
        await pipeline.Completion.WaitAsync(TimeSpan.FromSeconds(2));

        var detection = Assert.Single(Assert.Single(overlays).Detections);
        Assert.Equal(.94f, detection.Confidence);
        Assert.Equal(secondaryPerson.Bounds, detection.Bounds);
    }

    [Fact]
    public async Task SnapshotFailure_PersistsPartialEvidenceAndRaisesStorageHealth()
    {
        var source = new FakeVideoSource();
        var repository = new FakeAlarmRepository();
        var snapshots = new FakeSnapshotStore(succeed: false);
        await using var pipeline = CreatePipeline(source, new FakeModel("PersonPhone", [], Person(), Phone()), new FakeModel("SafetyHelmet", []), repository, snapshots, new FakeAlarmSink());
        var health = new List<PipelineHealth>();
        pipeline.HealthChanged += health.Add;

        await pipeline.StartAsync();
        for (var second = 0; second < 3; second++)
        {
            await source.WriteAsync(Frame(second + 1, T0.AddSeconds(second)));
            await WaitUntilAsync(() => pipeline.Metrics.ProcessedFrames >= second + 1);
        }
        source.Complete();
        await pipeline.Completion.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Single(repository.Inserted);
        Assert.False(repository.Inserted[0].EvidenceSaved);
        Assert.Contains(health, value => value.Component == "Storage" && value.State == PipelineHealthState.Degraded);
    }

    [Fact]
    public async Task StopAsync_StopsIntakeCancelsWorkersAndDisposesOwnedResources()
    {
        var source = new FakeVideoSource();
        var phone = new FakeModel("PersonPhone", [], Person());
        var helmet = new FakeModel("SafetyHelmet", []);
        await using var pipeline = CreatePipeline(source, phone, helmet, new FakeAlarmRepository(), new FakeSnapshotStore(), new FakeAlarmSink());
        await pipeline.StartAsync();
        await source.WriteAsync(Frame(1, T0));

        await pipeline.StopAsync();

        Assert.True(source.StopCalled);
        Assert.True(source.IsDisposed);
        Assert.True(phone.IsDisposed);
        Assert.True(helmet.IsDisposed);
        Assert.True(pipeline.Completion.IsCompleted);
    }

    private static DetectionPipeline CreatePipeline(
        FakeVideoSource source,
        FakeModel phone,
        FakeModel helmet,
        IAlarmRepository repository,
        ISnapshotStore snapshots,
        IAlarmSink sound,
        IObjectTracker? tracker = null,
        IBehaviorStrategy? phoneStrategy = null,
        IClock? clock = null,
        TimeSpan? overlayFreshness = null,
        Action<AlarmTransition>? transitionCreatedObserver = null)
    {
        var phoneProfile = StrategyProfile.PhoneDefaults();
        var helmetProfile = StrategyProfile.HelmetDefaults() with { Enabled = false };
        var options = new DetectionPipelineOptions(
            "line-1",
            FullFrameZone(),
            [phoneProfile, helmetProfile],
            [
                new PipelineModelSnapshot("PersonPhone", "Phone", "1.0", "sha-phone"),
                new PipelineModelSnapshot("SafetyHelmet", "Helmet", "1.0", "sha-helmet")
            ],
            overlayFreshness ?? TimeSpan.FromSeconds(2));
        return new DetectionPipeline(
            source,
            new LatestFrameBuffer(),
            phone,
            helmet,
            tracker ?? new IouObjectTracker(TimeSpan.FromSeconds(1)),
            new AlarmStateMachine(),
            [phoneStrategy ?? new ProximityStrategy(), new HeadCoverageStrategy()],
            repository,
            snapshots,
            sound,
            options,
            clock ?? new FakeClock(T0),
            transitionCreatedObserver);
    }

    private static NormalizedPolygon FullFrameZone() => new(
    [
        new NormalizedPoint(0, 0), new NormalizedPoint(1, 0),
        new NormalizedPoint(1, 1), new NormalizedPoint(0, 1)
    ]);

    private static VideoFrame Frame(long id, DateTimeOffset timestamp) => VideoFrame.CopyFromBgr(id, timestamp, 1, 1, [0, 0, 0], timestamp);

    private static Detection Person() => new("person", .95f, new NormalizedRect(.1f, .1f, .7f, .8f));

    private static Detection Phone() => new("phone", .9f, new NormalizedRect(.4f, .25f, .1f, .1f));

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!await condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private static int GetActiveAlarmCount(DetectionPipeline pipeline)
    {
        var field = typeof(DetectionPipeline).GetField("_activeEvents", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Active-alarm map was not found.");
        return ((System.Collections.IDictionary)field.GetValue(pipeline)!).Count;
    }

    private sealed class FakeVideoSource : IVideoSource
    {
        private readonly Channel<VideoFrame> _frames = Channel.CreateUnbounded<VideoFrame>();

        public string Id => "line-1";

        public event Action<VideoSourceStatus>? StatusChanged;

        public bool StopCalled { get; private set; }

        public bool IsDisposed { get; private set; }

        public TaskCompletionSource DisconnectStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            StatusChanged?.Invoke(new VideoSourceStatus(VideoSourceState.Streaming, "Streaming"));
            return Task.CompletedTask;
        }

        public IAsyncEnumerable<VideoFrame> Frames(CancellationToken cancellationToken = default) => _frames.Reader.ReadAllAsync(cancellationToken);

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            StopCalled = true;
            _frames.Writer.TryComplete();
            return Task.CompletedTask;
        }

        public ValueTask WriteAsync(VideoFrame frame) => _frames.Writer.WriteAsync(frame);

        public void Complete() => _frames.Writer.TryComplete();

        public void Disconnect()
        {
            DisconnectStarted.TrySetResult();
            StatusChanged?.Invoke(new VideoSourceStatus(VideoSourceState.Reconnecting, "Reconnecting"));
        }

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            _frames.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeModel(string purpose, List<string> order, params Detection[] detections) : IDetectionModel<RgbImageFrame>, IDisposable
    {
        public string Purpose { get; } = purpose;

        public string Version => "1.0";

        public bool IsDisposed { get; private set; }

        public ValueTask<IReadOnlyList<Detection>> DetectAsync(RgbImageFrame frame, CancellationToken cancellationToken)
        {
            order.Add(Purpose);
            return ValueTask.FromResult<IReadOnlyList<Detection>>(detections);
        }

        public void Dispose() => IsDisposed = true;
    }

    private sealed class FakeAlarmRepository : IAlarmRepository
    {
        public Task<AlarmEvent?> GetAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Inserted.FirstOrDefault(alarm => alarm.EventId == eventId));

        public List<AlarmEvent> Inserted { get; } = [];

        public List<(Guid EventId, DateTimeOffset EndedAt, float MaximumConfidence)> Ended { get; } = [];

        public Task InsertAsync(AlarmEvent alarmEvent, CancellationToken cancellationToken = default)
        {
            Inserted.Add(alarmEvent);
            return Task.CompletedTask;
        }

        public Task UpdateEndAsync(Guid eventId, DateTimeOffset endedAt, float maximumConfidence, CancellationToken cancellationToken = default)
        {
            Ended.Add((eventId, endedAt, maximumConfidence));
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AlarmEvent>> SearchAsync(AlarmFilter filter, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<int> CountAsync(AlarmFilter filter, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetDispositionAsync(Guid eventId, AlarmDisposition disposition, string disposedBy, DateTimeOffset disposedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeSnapshotStore(bool succeed = true) : ISnapshotStore
    {
        public List<Guid> SavedEventIds { get; } = [];

        public ValueTask<SnapshotSaveResult> SaveAsync(VideoFrame frame, Guid eventId, DateTimeOffset triggeredAt, CancellationToken cancellationToken = default)
        {
            SavedEventIds.Add(eventId);
            return ValueTask.FromResult(succeed
                ? SnapshotSaveResult.Success($"Snapshots/{eventId:D}.jpg")
                : SnapshotSaveResult.Failure("Disk full"));
        }
    }

    private sealed class FakeAlarmSink : IAlarmSink
    {
        public List<PipelineAlarm> Published { get; } = [];

        public ValueTask PublishAsync(PipelineAlarm alarm, CancellationToken cancellationToken = default)
        {
            Published.Add(alarm);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class BlockingBoundary
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WaitAsync(CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            return _release.Task.WaitAsync(cancellationToken);
        }

        public void Release() => _release.TrySetResult();
    }

    private sealed class BlockingTransitionObserver
    {
        private readonly ManualResetEventSlim _release = new();

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Observe(AlarmTransition transition)
        {
            if (transition.Kind != AlarmTransitionKind.Started) return;
            Entered.TrySetResult();
            _release.Wait();
        }

        public void Release() => _release.Set();
    }

    private sealed class BlockingInsertRepository(IAlarmRepository inner, BlockingBoundary boundary) : IAlarmRepository
    {
        public Task<AlarmEvent?> GetAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            inner.GetAsync(eventId, cancellationToken);

        public async Task InsertAsync(AlarmEvent alarmEvent, CancellationToken cancellationToken = default)
        {
            await boundary.WaitAsync(cancellationToken);
            await inner.InsertAsync(alarmEvent, cancellationToken);
        }

        public Task UpdateEndAsync(Guid eventId, DateTimeOffset endedAt, float maximumConfidence, CancellationToken cancellationToken = default) =>
            inner.UpdateEndAsync(eventId, endedAt, maximumConfidence, cancellationToken);

        public Task<IReadOnlyList<AlarmEvent>> SearchAsync(AlarmFilter filter, int page, int pageSize, CancellationToken cancellationToken = default) =>
            inner.SearchAsync(filter, page, pageSize, cancellationToken);

        public Task<int> CountAsync(AlarmFilter filter, CancellationToken cancellationToken = default) => inner.CountAsync(filter, cancellationToken);

        public Task SetDispositionAsync(Guid eventId, AlarmDisposition disposition, string disposedBy, DateTimeOffset disposedAt, CancellationToken cancellationToken = default) =>
            inner.SetDispositionAsync(eventId, disposition, disposedBy, disposedAt, cancellationToken);
    }

    private sealed class BlockingSnapshotStore(BlockingBoundary boundary) : ISnapshotStore
    {
        public async ValueTask<SnapshotSaveResult> SaveAsync(
            VideoFrame frame,
            Guid eventId,
            DateTimeOffset triggeredAt,
            CancellationToken cancellationToken = default)
        {
            await boundary.WaitAsync(cancellationToken);
            return SnapshotSaveResult.Success($"Snapshots/{eventId:D}.jpg");
        }
    }

    private sealed class AlwaysUnknownStrategy : IBehaviorStrategy
    {
        public string StrategyType => "Proximity";

        public BehaviorEvidence Evaluate(BehaviorContext context) => new(EvidenceState.Unknown, 0, StrategyType, "ambiguous");
    }

    private sealed class SequenceTracker(int expireOnUpdate) : IObjectTracker
    {
        private int _updateCount;

        public IReadOnlyList<int> ExpiredTrackIds { get; private set; } = [];

        public IReadOnlyList<TrackedPerson> Update(IReadOnlyList<Detection> people, DateTimeOffset observedAt)
        {
            _updateCount++;
            ExpiredTrackIds = _updateCount == expireOnUpdate ? [1] : [];
            return people.Select(person => new TrackedPerson(1, person, observedAt)).ToArray();
        }
    }

    private sealed class FakeClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }
}
