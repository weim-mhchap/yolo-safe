using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;
using YoloSafe.Core.Services;
using YoloSafe.Infrastructure.Alerts;
using YoloSafe.Infrastructure.Inference;
using YoloSafe.Infrastructure.Storage;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Pipeline;

public sealed record PipelineModelSnapshot(string Purpose, string Name, string Version, string Sha256);

public sealed record PipelineDetectionZone(
    string Name,
    NormalizedPolygon Polygon,
    IReadOnlySet<string> ViolationTypes);

public sealed record DetectionPipelineOptions(
    string VideoSourceId,
    NormalizedPolygon DetectionZone,
    IReadOnlyList<StrategyProfile> StrategyProfiles,
    IReadOnlyList<PipelineModelSnapshot> ModelSnapshots,
    TimeSpan OverlayFreshness,
    IReadOnlyList<PipelineDetectionZone>? DetectionZones = null)
{
    public DetectionPipelineOptions Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(VideoSourceId);
        ArgumentNullException.ThrowIfNull(DetectionZone);
        ArgumentNullException.ThrowIfNull(StrategyProfiles);
        ArgumentNullException.ThrowIfNull(ModelSnapshots);
        if (OverlayFreshness < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(OverlayFreshness));
        if (DetectionZones?.Any(zone => zone is null) == true) throw new ArgumentException("Detection zones cannot contain null values.", nameof(DetectionZones));
        return this;
    }
}

public sealed record PreviewFrame(
    long FrameId,
    DateTimeOffset SourceTimestamp,
    DateTimeOffset CapturedAt,
    int Width,
    int Height,
    ReadOnlyMemory<byte> BgrPixels);

public sealed record PipelineOverlay(
    long FrameId,
    DateTimeOffset SourceTimestamp,
    IReadOnlyList<Detection> Detections,
    IReadOnlyList<TrackedPerson> TrackedPeople,
    IReadOnlyDictionary<string, BehaviorEvidence> EvidenceByTrackAndViolation);

public sealed record PipelineAlarm(AlarmEvent Event, string? EvidenceError);

public enum PipelineHealthState
{
    Healthy,
    Degraded,
    Unknown,
    Stopped
}

public sealed record PipelineHealth(string Component, PipelineHealthState State, string Detail);

/// <summary>
/// Capacity-one, sequential two-model detection loop. External video, storage and sound resources are injectable.
/// </summary>
public sealed class DetectionPipeline : IAsyncDisposable
{
    private readonly IVideoSource _videoSource;
    private readonly LatestFrameBuffer _frameBuffer;
    private readonly IDetectionModel<RgbImageFrame> _phoneModel;
    private readonly IDetectionModel<RgbImageFrame> _helmetModel;
    private readonly IObjectTracker _tracker;
    private readonly AlarmStateMachine _stateMachine;
    private readonly IReadOnlyDictionary<string, IBehaviorStrategy> _strategies;
    private readonly IAlarmRepository _alarmRepository;
    private readonly ISnapshotStore _snapshotStore;
    private readonly IAlarmSink _alarmSink;
    private readonly DetectionPipelineOptions _options;
    private readonly IClock _clock;
    private readonly Action<AlarmTransition>? _transitionCreatedObserver;
    private readonly object _lifecycleGate = new();
    private readonly object _stateGate = new();
    private readonly SemaphoreSlim _alarmLifecycleGate = new(1, 1);
    private readonly Dictionary<AlarmKey, ActiveAlarmEntry> _activeEvents = [];
    private int[] _lastTrackIds = [];
    private long _sourceGeneration;
    private DateTimeOffset _latestSourceLossAt;
    private CancellationTokenSource? _runCancellation;
    private Task? _pumpTask;
    private Task? _workerTask;
    private Task _completion = Task.CompletedTask;
    private Task _statusCloseTask = Task.CompletedTask;
    private bool _started;
    private bool _stopped;
    private bool _resourcesDisposed;

    public DetectionPipeline(
        IVideoSource videoSource,
        LatestFrameBuffer frameBuffer,
        IDetectionModel<RgbImageFrame> phoneModel,
        IDetectionModel<RgbImageFrame> helmetModel,
        IObjectTracker tracker,
        AlarmStateMachine stateMachine,
        IEnumerable<IBehaviorStrategy> strategies,
        IAlarmRepository alarmRepository,
        ISnapshotStore snapshotStore,
        IAlarmSink alarmSink,
        DetectionPipelineOptions options,
        IClock? clock = null,
        Action<AlarmTransition>? transitionCreatedObserver = null)
    {
        _videoSource = videoSource ?? throw new ArgumentNullException(nameof(videoSource));
        _frameBuffer = frameBuffer ?? throw new ArgumentNullException(nameof(frameBuffer));
        _phoneModel = phoneModel ?? throw new ArgumentNullException(nameof(phoneModel));
        _helmetModel = helmetModel ?? throw new ArgumentNullException(nameof(helmetModel));
        _tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));
        _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
        ArgumentNullException.ThrowIfNull(strategies);
        _strategies = strategies.ToDictionary(strategy => strategy.StrategyType, StringComparer.OrdinalIgnoreCase);
        _alarmRepository = alarmRepository ?? throw new ArgumentNullException(nameof(alarmRepository));
        _snapshotStore = snapshotStore ?? throw new ArgumentNullException(nameof(snapshotStore));
        _alarmSink = alarmSink ?? throw new ArgumentNullException(nameof(alarmSink));
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
        _clock = clock ?? SystemClock.Instance;
        _transitionCreatedObserver = transitionCreatedObserver;
    }

    public event Action<PreviewFrame>? PreviewAvailable;

    public event Action<PipelineOverlay>? OverlayAvailable;

    public event Action<PipelineAlarm>? AlarmRaised;

    public event Action<PipelineHealth>? HealthChanged;

    public event Action<PipelineMetrics>? MetricsChanged;

    public PipelineMetrics Metrics { get; } = new();

    public Task Completion
    {
        get
        {
            lock (_lifecycleGate) return _completion;
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_lifecycleGate)
        {
            if (_started) throw new InvalidOperationException("The detection pipeline is already started.");
            if (_stopped) throw new InvalidOperationException("A stopped detection pipeline cannot be restarted.");
            _started = true;
            _runCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _videoSource.StatusChanged += OnVideoStatusChanged;
        }

        try
        {
            await _videoSource.StartAsync(cancellationToken).ConfigureAwait(false);
            var runToken = _runCancellation.Token;
            _workerTask = Task.Run(() => InferenceLoopAsync(runToken), CancellationToken.None);
            _pumpTask = Task.Run(() => PumpFramesAsync(runToken), CancellationToken.None);
            lock (_lifecycleGate) _completion = CompleteRunAsync(_pumpTask, _workerTask);
            PublishHealth("Pipeline", PipelineHealthState.Healthy, "Detection pipeline started.");
        }
        catch
        {
            lock (_lifecycleGate) _started = false;
            _videoSource.StatusChanged -= OnVideoStatusChanged;
            _runCancellation.Dispose();
            _runCancellation = null;
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Task? pump;
        Task? worker;
        Task statusCloseTask;
        CancellationTokenSource? runCancellation;
        lock (_lifecycleGate)
        {
            if (_stopped) return;
            _stopped = true;
            pump = _pumpTask;
            worker = _workerTask;
            runCancellation = _runCancellation;
            statusCloseTask = _statusCloseTask;
        }

        _videoSource.StatusChanged -= OnVideoStatusChanged;
        // Request inference cancellation before releasing a potentially blocking native
        // capture so both shutdown paths can make progress at the same time.
        runCancellation?.Cancel();
        await _videoSource.StopAsync(cancellationToken).ConfigureAwait(false);
        if (pump is not null) await IgnoreRunCancellationAsync(pump, runCancellation).ConfigureAwait(false);

        _frameBuffer.Complete();
        if (worker is not null) await IgnoreRunCancellationAsync(worker, runCancellation).ConfigureAwait(false);
        await statusCloseTask.WaitAsync(cancellationToken).ConfigureAwait(false);

        await DisposeOwnedResourcesAsync().ConfigureAwait(false);
        PublishHealth("Pipeline", PipelineHealthState.Stopped, "Detection pipeline stopped.");
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task PumpFramesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var frame in _videoSource.Frames(cancellationToken).ConfigureAwait(false))
            {
                var preview = new PreviewFrame(
                    frame.Id,
                    frame.SourceTimestamp,
                    frame.CapturedAt,
                    frame.Width,
                    frame.Height,
                    frame.CopyBgrPixels());
                Metrics.RecordPreview();
                PreviewAvailable?.Invoke(preview);
                _frameBuffer.Publish(frame);
                UpdateBackpressureMetrics();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            _frameBuffer.Complete();
        }
    }

    private async Task InferenceLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            VideoFrame frame;
            try
            {
                frame = await _frameBuffer.ReadLatestAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                break;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            using (frame)
            {
                await ProcessFrameAsync(frame, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task ProcessFrameAsync(VideoFrame frame, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var rgb = frame.ToRgbImageFrame();
            var phoneDetections = await _phoneModel.DetectAsync(rgb, cancellationToken).ConfigureAwait(false);
            var helmetDetections = await _helmetModel.DetectAsync(rgb, cancellationToken).ConfigureAwait(false);
            var detections = MergeCrossModelDetections(phoneDetections, helmetDetections);
            var people = phoneDetections
                .Where(detection => string.Equals(detection.Label, "person", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            IReadOnlyList<TrackedPerson> trackedPeople;
            IReadOnlyList<int> expiredTrackIds;
            List<(AlarmTransition Transition, StrategyProfile Profile, long SourceGeneration)> transitions = [];
            var evidence = new Dictionary<string, BehaviorEvidence>(StringComparer.Ordinal);
            lock (_stateGate)
            {
                trackedPeople = _tracker.Update(people, frame.SourceTimestamp);
                expiredTrackIds = _tracker.ExpiredTrackIds.ToArray();
                _stateMachine.ExpireTracks(expiredTrackIds);
                _lastTrackIds = trackedPeople.Select(person => person.TrackId).Distinct().ToArray();

                foreach (var person in trackedPeople)
                foreach (var profile in _options.StrategyProfiles)
                {
                    var result = Evaluate(person, trackedPeople, detections, profile, frame.SourceTimestamp);
                    evidence[$"{person.TrackId}:{profile.ViolationType}"] = result;
                    var transition = _stateMachine.Update(person.TrackId, profile.ViolationType, result, profile, frame.SourceTimestamp);
                    if (transition is not null)
                    {
                        transitions.Add((transition, profile, _sourceGeneration));
                    }
                    ObserveActiveConfidence(person.TrackId, profile.ViolationType, result.Confidence);
                }
            }

            await CloseActiveTracksAsync(expiredTrackIds, frame.SourceTimestamp, cancellationToken).ConfigureAwait(false);

            foreach (var item in transitions)
            {
                _transitionCreatedObserver?.Invoke(item.Transition);
                await ApplyTransitionAsync(
                    item.Transition,
                    item.Profile,
                    item.SourceGeneration,
                    frame,
                    detections,
                    trackedPeople,
                    cancellationToken).ConfigureAwait(false);
            }

            var age = _clock.UtcNow - frame.CapturedAt;
            if (age < TimeSpan.Zero) age = TimeSpan.Zero;
            Metrics.EndToEndAge = age;
            if (age <= _options.OverlayFreshness)
            {
                OverlayAvailable?.Invoke(new PipelineOverlay(
                    frame.Id,
                    frame.SourceTimestamp,
                    Array.AsReadOnly(detections),
                    Array.AsReadOnly(trackedPeople.ToArray()),
                    new System.Collections.ObjectModel.ReadOnlyDictionary<string, BehaviorEvidence>(evidence)));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            PublishHealth("Inference", PipelineHealthState.Unknown, $"Frame inference failed ({exception.GetType().Name}).");
        }
        finally
        {
            stopwatch.Stop();
            Metrics.RecordInference(stopwatch.Elapsed);
            UpdateBackpressureMetrics();
            MetricsChanged?.Invoke(Metrics);
        }
    }

    private static Detection[] MergeCrossModelDetections(
        IReadOnlyList<Detection> primaryDetections,
        IReadOnlyList<Detection> secondaryDetections)
    {
        const float duplicateIouThreshold = .5f;
        var merged = primaryDetections.ToList();
        foreach (var candidate in secondaryDetections)
        {
            var duplicateIndex = merged.FindIndex(existing =>
                string.Equals(existing.Label, candidate.Label, StringComparison.OrdinalIgnoreCase) &&
                existing.Bounds.IntersectionOverUnion(candidate.Bounds) >= duplicateIouThreshold);
            if (duplicateIndex < 0)
            {
                merged.Add(candidate);
            }
            else if (candidate.Confidence > merged[duplicateIndex].Confidence)
            {
                merged[duplicateIndex] = candidate;
            }
        }
        return merged.ToArray();
    }

    private BehaviorEvidence Evaluate(
        TrackedPerson person,
        IReadOnlyList<TrackedPerson> trackedPeople,
        IReadOnlyList<Detection> detections,
        StrategyProfile profile,
        DateTimeOffset observedAt)
    {
        if (!_strategies.TryGetValue(profile.StrategyType, out var strategy))
        {
            PublishHealth("Strategy", PipelineHealthState.Degraded, $"Strategy '{profile.StrategyType}' is unavailable.");
            return new BehaviorEvidence(EvidenceState.Unknown, 0, profile.StrategyType, "Configured strategy is unavailable.");
        }

        var configuredZones = _options.DetectionZones;
        if (configuredZones is null)
        {
            return strategy.Evaluate(new BehaviorContext(
                person, detections, _options.DetectionZone, profile, observedAt, trackedPeople));
        }

        var applicableZones = configuredZones
            .Where(zone => zone.ViolationTypes.Contains(profile.ViolationType) && zone.Polygon.Contains(person.Person.Bounds.Center))
            .ToArray();
        if (applicableZones.Length == 0)
            return new BehaviorEvidence(EvidenceState.Clear, 1, profile.StrategyType, "Tracked person is outside configured detection zones.");

        var results = applicableZones.Select(zone => strategy.Evaluate(new BehaviorContext(
            person, detections, zone.Polygon, profile, observedAt, trackedPeople))).ToArray();
        return results.Where(result => result.State == EvidenceState.Candidate).OrderByDescending(result => result.Confidence).FirstOrDefault()
            ?? results.FirstOrDefault(result => result.State == EvidenceState.Unknown)
            ?? results[0];
    }

    private async Task ApplyTransitionAsync(
        AlarmTransition transition,
        StrategyProfile profile,
        long sourceGeneration,
        VideoFrame frame,
        IReadOnlyList<Detection> detections,
        IReadOnlyList<TrackedPerson> trackedPeople,
        CancellationToken cancellationToken)
    {
        await _alarmLifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ApplyTransitionCoreAsync(
                transition, profile, frame, detections, trackedPeople, cancellationToken).ConfigureAwait(false);
            if (transition.Kind == AlarmTransitionKind.Started)
            {
                await CloseStartedAcrossSourceLossAsync(
                    transition.TrackId,
                    transition.ViolationType,
                    sourceGeneration,
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _alarmLifecycleGate.Release();
        }
    }

    private async Task ApplyTransitionCoreAsync(
        AlarmTransition transition,
        StrategyProfile profile,
        VideoFrame frame,
        IReadOnlyList<Detection> detections,
        IReadOnlyList<TrackedPerson> trackedPeople,
        CancellationToken cancellationToken)
    {
        var key = new AlarmKey(transition.TrackId, transition.ViolationType);
        if (transition.Kind == AlarmTransitionKind.Ended)
        {
            ActiveAlarmEntry? active = null;
            lock (_stateGate) _activeEvents.Remove(key, out active);
            if (active is not null && transition.EndedAt is { } endedAt)
            {
                try
                {
                    await _alarmRepository.UpdateEndAsync(active.EventId, endedAt, transition.MaximumConfidence, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    PublishHealth("Database", PipelineHealthState.Degraded, $"Alarm end update failed ({exception.GetType().Name}).");
                }
            }
            return;
        }

        var eventId = Guid.NewGuid();
        SnapshotSaveResult snapshot;
        try
        {
            var annotations = trackedPeople
                .Select(person => new SnapshotAnnotation(
                    $"person T{person.TrackId}", person.Person.Confidence, person.Person.Bounds))
                .Concat(detections
                    .Where(detection => !string.Equals(detection.Label, "person", StringComparison.OrdinalIgnoreCase))
                    .Select(detection => new SnapshotAnnotation(
                        detection.Label, detection.Confidence, detection.Bounds)))
                .ToArray();
            snapshot = await _snapshotStore.SaveEvidenceAsync(
                frame,
                eventId,
                transition.TriggeredAt,
                new SnapshotEvidence(
                    transition.ViolationType,
                    transition.TrackId,
                    transition.MaximumConfidence,
                    Array.AsReadOnly(annotations)),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            snapshot = SnapshotSaveResult.Failure($"Snapshot save failed ({exception.GetType().Name}).");
        }

        if (!snapshot.Succeeded)
        {
            PublishHealth("Storage", PipelineHealthState.Degraded, snapshot.Error ?? "Snapshot save failed.");
        }

        var alarmEvent = new AlarmEvent(
            eventId,
            _options.VideoSourceId,
            transition.TrackId,
            transition.ViolationType,
            transition.FirstSeenAt,
            transition.TriggeredAt,
            null,
            transition.MaximumConfidence,
            JsonSerializer.Serialize(profile),
            JsonSerializer.Serialize(_options.ModelSnapshots),
            snapshot.RelativePath,
            snapshot.Succeeded);
        var pipelineAlarm = new PipelineAlarm(alarmEvent, snapshot.Error);

        try
        {
            await _alarmRepository.InsertAsync(alarmEvent, cancellationToken).ConfigureAwait(false);
            lock (_stateGate) _activeEvents[key] = new ActiveAlarmEntry(eventId, transition.MaximumConfidence);
        }
        catch (Exception exception)
        {
            PublishHealth("Database", PipelineHealthState.Degraded, $"Alarm persistence failed ({exception.GetType().Name}).");
        }

        try
        {
            await _alarmSink.PublishAsync(pipelineAlarm, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            PublishHealth("Sound", PipelineHealthState.Degraded, $"Alarm sound failed ({exception.GetType().Name}).");
        }

        AlarmRaised?.Invoke(pipelineAlarm);
    }

    private void OnVideoStatusChanged(VideoSourceStatus status)
    {
        var state = status.State switch
        {
            VideoSourceState.Streaming => PipelineHealthState.Healthy,
            VideoSourceState.Reconnecting or VideoSourceState.Offline or VideoSourceState.Faulted => PipelineHealthState.Unknown,
            VideoSourceState.Stopped or VideoSourceState.Completed => PipelineHealthState.Stopped,
            _ => PipelineHealthState.Degraded
        };
        if (state == PipelineHealthState.Unknown)
        {
            int[] expiredTrackIds;
            lock (_stateGate)
            {
                expiredTrackIds = _lastTrackIds;
                _sourceGeneration++;
                _latestSourceLossAt = _clock.UtcNow;
                _stateMachine.ExpireTracks(expiredTrackIds);
                _lastTrackIds = [];
            }
            lock (_lifecycleGate)
            {
                _statusCloseTask = CloseAfterAsync(_statusCloseTask, expiredTrackIds, _clock.UtcNow);
            }
        }
        PublishHealth("Video", state, status.Detail);
    }

    private void PublishHealth(string component, PipelineHealthState state, string detail) =>
        HealthChanged?.Invoke(new PipelineHealth(component, state, detail));

    private void UpdateBackpressureMetrics()
    {
        Metrics.DroppedFrames = _frameBuffer.DroppedFrames;
        Metrics.QueueDepth = _frameBuffer.QueueDepth;
    }

    private void ObserveActiveConfidence(int trackId, string violationType, float confidence)
    {
        var key = new AlarmKey(trackId, violationType);
        if (_activeEvents.TryGetValue(key, out var active) && confidence > active.MaximumConfidence)
        {
            _activeEvents[key] = active with { MaximumConfidence = confidence };
        }
    }

    private async Task CloseAfterAsync(Task previous, IReadOnlyList<int> trackIds, DateTimeOffset endedAt)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch
        {
            // Each close publishes its own health; an earlier failure must not suppress later cleanup.
        }
        await CloseActiveTracksAsync(trackIds, endedAt, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task CloseActiveTracksAsync(
        IReadOnlyList<int> trackIds,
        DateTimeOffset endedAt,
        CancellationToken cancellationToken)
    {
        if (trackIds.Count == 0) return;
        await _alarmLifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<ActiveAlarmEntry> active;
            var expired = trackIds.ToHashSet();
            lock (_stateGate)
            {
                var keys = _activeEvents.Keys.Where(key => expired.Contains(key.TrackId)).ToArray();
                active = keys.Select(key => _activeEvents[key]).ToList();
                foreach (var key in keys) _activeEvents.Remove(key);
            }

            foreach (var entry in active)
            {
                try
                {
                    await _alarmRepository.UpdateEndAsync(
                        entry.EventId,
                        endedAt,
                        entry.MaximumConfidence,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    PublishHealth("Database", PipelineHealthState.Degraded, $"Alarm expiry update failed ({exception.GetType().Name}).");
                }
            }
        }
        finally
        {
            _alarmLifecycleGate.Release();
        }
    }

    private async Task CloseStartedAcrossSourceLossAsync(
        int trackId,
        string violationType,
        long transitionGeneration,
        CancellationToken cancellationToken)
    {
        ActiveAlarmEntry? active = null;
        DateTimeOffset endedAt;
        lock (_stateGate)
        {
            if (_sourceGeneration == transitionGeneration) return;
            endedAt = _latestSourceLossAt;
            _activeEvents.Remove(new AlarmKey(trackId, violationType), out active);
        }

        if (active is null) return;
        try
        {
            await _alarmRepository.UpdateEndAsync(
                active.EventId,
                endedAt,
                active.MaximumConfidence,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            PublishHealth("Database", PipelineHealthState.Degraded, $"Alarm source-loss update failed ({exception.GetType().Name}).");
        }
    }

    private static async Task CompleteRunAsync(Task pump, Task worker)
    {
        await pump.ConfigureAwait(false);
        await worker.ConfigureAwait(false);
    }

    private static async Task IgnoreRunCancellationAsync(Task task, CancellationTokenSource? cancellation)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation?.IsCancellationRequested == true)
        {
        }
    }

    private async ValueTask DisposeOwnedResourcesAsync()
    {
        if (_resourcesDisposed) return;
        _resourcesDisposed = true;
        await _frameBuffer.DisposeAsync().ConfigureAwait(false);
        await _videoSource.DisposeAsync().ConfigureAwait(false);
        if (_phoneModel is IAsyncDisposable asyncPhone) await asyncPhone.DisposeAsync().ConfigureAwait(false);
        else if (_phoneModel is IDisposable phone) phone.Dispose();
        if (_helmetModel is IAsyncDisposable asyncHelmet) await asyncHelmet.DisposeAsync().ConfigureAwait(false);
        else if (_helmetModel is IDisposable helmet) helmet.Dispose();
        _alarmLifecycleGate.Dispose();
        _runCancellation?.Dispose();
    }

    private sealed record AlarmKey(int TrackId, string ViolationType);

    private sealed record ActiveAlarmEntry(Guid EventId, float MaximumConfidence);

    private sealed class SystemClock : IClock
    {
        public static SystemClock Instance { get; } = new();

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
