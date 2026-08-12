# YOLO Safe Video Monitoring Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a production-oriented, offline-capable .NET 9 WPF application that monitors one RTSP/USB/file video source, runs replaceable ONNX person/phone and helmet detectors, applies configurable temporal strategies, and records deduplicated alarms with screenshots in SQLite.

**Architecture:** Keep rule and state-machine code in `YoloSafe.Core`, native video/inference/storage adapters in `YoloSafe.Infrastructure`, and MVVM presentation in `YoloSafe.App`. A single bounded latest-frame pipeline feeds sequential model inference, tracking, association, strategies, and an alarm state machine; startup composes the services only after configuration, storage, schema, and model validation succeed.

**Tech Stack:** .NET 9 WPF; CommunityToolkit.Mvvm 8.4.2; Microsoft.Data.Sqlite 9.0.18; Microsoft.ML.OnnxRuntime.Gpu 1.28.0; OpenCvSharp4.Windows 4.13.0.20260627; NLog 6.1.4; xUnit 2.9.3; Microsoft.NET.Test.Sdk 18.8.1; xunit.runner.visualstudio 3.1.5; coverlet.collector 10.0.1.

## Global Constraints

- Target `net9.0-windows`, x64, nullable enabled, implicit usings enabled; production machine is Windows and offline.
- Prefer permissively licensed runtime dependencies, datasets, and model packages; do not add Ultralytics code or weights. FFmpeg is the sole pre-approved LGPL 2.1 exception and must ship as replaceable dynamic DLLs with license, copyright, source-acquisition, and relinking/replacement notices.
- Single video source in v1: RTSP, USB camera, or local file; preview and inference are independent.
- Inference input is a capacity-one latest-frame slot; never accumulate an unbounded video backlog.
- GPU modes are `Auto`, `Cuda`, and `Cpu`; `AllowCpuFallback` defaults to `true`, and every fallback is visible in the UI.
- Phone rule is selectable `Proximity`; helmet rule is selectable `HeadCoverage`; all thresholds and durations come from persisted profiles.
- Default trigger durations: phone 2 seconds, no helmet 1 second; default retention 90 days.
- Unknown head state, stream failure, stale result, model failure, or ambiguous association is `UNKNOWN`, never a violation.
- WPF uses the supplied dark industrial theme, Microsoft YaHei UI, MVVM, async I/O, visible keyboard focus, and text plus color for status.
- SQLite paths resolve from `AppContext.BaseDirectory`; use parameters, foreign keys, WAL, transactions, and database pagination.
- Model activation requires manifest, labels, license metadata, SHA-256, decoder/input contract checks, and an explicit baseline/production-validation state.
- Model binaries and captured production media are not committed to Git; development acquisition scripts place them under ignored local folders.
- Each implementation task follows TDD: add a failing focused test, observe the expected failure, implement minimally, rerun focused and affected tests, then commit.

---

## Planned File Structure

```text
YoloSafe.sln
Directory.Build.props
Directory.Packages.props
src/
  YoloSafe.Core/
    Geometry/NormalizedPoint.cs
    Geometry/NormalizedPolygon.cs
    Models/Detection.cs
    Models/TrackedPerson.cs
    Models/BehaviorEvidence.cs
    Models/AlarmEvent.cs
    Configuration/StrategyProfile.cs
    Configuration/InferenceOptions.cs
    Abstractions/IDetectionModel.cs
    Abstractions/IObjectTracker.cs
    Abstractions/IBehaviorStrategy.cs
    Abstractions/IClock.cs
    Services/DetectionAssociator.cs
    Services/IouObjectTracker.cs
    Services/AlarmStateMachine.cs
    Strategies/ProximityStrategy.cs
    Strategies/HeadCoverageStrategy.cs
  YoloSafe.Infrastructure/
    Paths/AppPaths.cs
    Video/VideoFrame.cs
    Video/IVideoSource.cs
    Video/OpenCvVideoSource.cs
    Video/LatestFrameBuffer.cs
    Inference/ModelManifest.cs
    Inference/ModelPackageService.cs
    Inference/OnnxDetectionModel.cs
    Inference/Decoders/YoloXDecoder.cs
    Persistence/SqliteDatabase.cs
    Persistence/SchemaMigrator.cs
    Persistence/AlarmRepository.cs
    Persistence/ConfigurationRepository.cs
    Security/DpapiSecretProtector.cs
    Storage/SnapshotStore.cs
    Storage/RetentionService.cs
    Pipeline/DetectionPipeline.cs
    Alerts/SoundAlarmSink.cs
  YoloSafe.App/
    App.xaml
    App.xaml.cs
    Themes/DarkTheme.xaml
    Views/MainWindow.xaml
    Views/LiveMonitorView.xaml
    Views/AlarmHistoryView.xaml
    Views/SettingsView.xaml
    Views/ZoneEditorDialog.xaml
    ViewModels/MainViewModel.cs
    ViewModels/LiveMonitorViewModel.cs
    ViewModels/AlarmHistoryViewModel.cs
    ViewModels/SettingsViewModel.cs
    ViewModels/ZoneEditorViewModel.cs
    Converters/StatusToBrushConverter.cs
    appsettings.json
    NLog.config
tests/
  YoloSafe.Core.Tests/
  YoloSafe.Infrastructure.Tests/
  YoloSafe.App.Tests/
tools/model-preparation/
  Get-PermissiveModels.ps1
  New-ModelManifest.ps1
docs/model-sources.md
docs/operator-guide.md
scripts/verify.ps1
```

## Task 1: Solution Skeleton, Central Packages, Theme, and Smoke Test

**Files:**
- Create: `YoloSafe.sln`, `Directory.Build.props`, `Directory.Packages.props`
- Create: `src/YoloSafe.Core/YoloSafe.Core.csproj`
- Create: `src/YoloSafe.Infrastructure/YoloSafe.Infrastructure.csproj`
- Create: `src/YoloSafe.App/YoloSafe.App.csproj`, `src/YoloSafe.App/App.xaml`, `src/YoloSafe.App/App.xaml.cs`
- Create: `src/YoloSafe.App/Themes/DarkTheme.xaml`, `src/YoloSafe.App/Views/MainWindow.xaml`
- Create: `tests/YoloSafe.Core.Tests/YoloSafe.Core.Tests.csproj`, `tests/YoloSafe.Core.Tests/SolutionSmokeTests.cs`
- Modify: `.gitignore`

**Interfaces:**
- Consumes: confirmed design document and `wpf-net9-sqlite` theme asset.
- Produces: buildable `YoloSafe.sln`; projects `YoloSafe.Core`, `YoloSafe.Infrastructure`, `YoloSafe.App`; xUnit test infrastructure.

- [ ] **Step 1: Create the solution and project files with central package versions**

Use the `wpf-net9-sqlite` project template and dark-theme asset. Set `TargetFramework=net9.0-windows`, `RuntimeIdentifier=win-x64`, `PlatformTarget=x64`, and project references App → Core/Infrastructure and Infrastructure → Core. Pin every package to the exact version listed in the header.

- [ ] **Step 2: Write the failing solution smoke test**

```csharp
public sealed class SolutionSmokeTests
{
    [Fact]
    public void CoreAssembly_HasExpectedName() =>
        Assert.Equal("YoloSafe.Core", typeof(SolutionSmokeTests).Assembly
            .GetReferencedAssemblies().Single(x => x.Name == "YoloSafe.Core").Name);
}
```

- [ ] **Step 3: Run the test and confirm the missing reference/build failure**

Run: `dotnet test .\tests\YoloSafe.Core.Tests\YoloSafe.Core.Tests.csproj -c Release`

Expected: FAIL before the Core project/reference is complete.

- [ ] **Step 4: Finish App startup shell and merge `Themes/DarkTheme.xaml`**

The window displays application name, three navigation labels, and a neutral “系统尚未初始化” status. No business work runs in `App.xaml.cs` yet.

- [ ] **Step 5: Restore, test, and build**

Run: `dotnet restore .\YoloSafe.sln`

Run: `dotnet test .\YoloSafe.sln -c Release --no-restore`

Run: `dotnet build .\YoloSafe.sln -c Release --no-restore`

Expected: all tests pass; zero C# and XAML errors.

- [ ] **Step 6: Commit**

```powershell
git add YoloSafe.sln Directory.Build.props Directory.Packages.props src tests .gitignore
git commit -m "build: scaffold YOLO Safe solution"
```

## Task 2: Core Geometry, Detection Contracts, and Configuration Validation

**Files:**
- Create: `src/YoloSafe.Core/Geometry/NormalizedPoint.cs`, `src/YoloSafe.Core/Geometry/NormalizedRect.cs`, `src/YoloSafe.Core/Geometry/NormalizedPolygon.cs`
- Create: `src/YoloSafe.Core/Models/Detection.cs`, `src/YoloSafe.Core/Models/TrackedPerson.cs`, `src/YoloSafe.Core/Models/BehaviorEvidence.cs`, `src/YoloSafe.Core/Models/AlarmEvent.cs`
- Create: `src/YoloSafe.Core/Configuration/StrategyProfile.cs`, `src/YoloSafe.Core/Configuration/InferenceOptions.cs`
- Create: `src/YoloSafe.Core/Abstractions/IDetectionModel.cs`, `src/YoloSafe.Core/Abstractions/IObjectTracker.cs`, `src/YoloSafe.Core/Abstractions/IBehaviorStrategy.cs`, `src/YoloSafe.Core/Abstractions/IClock.cs`
- Test: `tests/YoloSafe.Core.Tests/Geometry/NormalizedPolygonTests.cs`, `tests/YoloSafe.Core.Tests/Configuration/StrategyProfileTests.cs`

**Interfaces:**
- Produces: `Detection(string Label, float Confidence, NormalizedRect Bounds)`; `TrackedPerson(int TrackId, Detection Person, DateTimeOffset SeenAt)`; `IBehaviorStrategy.Evaluate(BehaviorContext context)` returning `BehaviorEvidence`.

- [ ] **Step 1: Write failing polygon and configuration tests**

```csharp
[Fact]
public void Contains_ReturnsTrue_ForPointInsideConcavePolygon()
{
    var polygon = new NormalizedPolygon([new(0,0), new(1,0), new(1,.4), new(.4,.4), new(.4,1), new(0,1)]);
    Assert.True(polygon.Contains(new NormalizedPoint(.2, .8)));
    Assert.False(polygon.Contains(new NormalizedPoint(.8, .8)));
}

[Fact]
public void Validate_RejectsNegativeTriggerDuration() =>
    Assert.Throws<ArgumentOutOfRangeException>(() => StrategyProfile.PhoneDefaults() with
    { TriggerDuration = TimeSpan.FromSeconds(-1) });
```

- [ ] **Step 2: Run focused tests and observe missing-type failures**

Run: `dotnet test .\tests\YoloSafe.Core.Tests\YoloSafe.Core.Tests.csproj -c Release --filter "NormalizedPolygonTests|StrategyProfileTests"`

- [ ] **Step 3: Implement immutable normalized geometry and domain contracts**

Clamp neither points nor rectangles silently. Constructors reject NaN, infinity, coordinates outside 0–1, non-positive rectangles, and polygons with fewer than three vertices. Use ray casting with an explicit point-on-edge result of `true`.

- [ ] **Step 4: Implement validated default profiles**

`PhoneDefaults()` returns `StrategyType="Proximity"`, trigger 2 s; `HelmetDefaults()` returns `StrategyType="HeadCoverage"`, trigger 1 s. Both include confidence, miss tolerance, cooldown, and association thresholds as named properties.

- [ ] **Step 5: Run Core tests**

Run: `dotnet test .\tests\YoloSafe.Core.Tests\YoloSafe.Core.Tests.csproj -c Release`

Expected: PASS.

- [ ] **Step 6: Commit**

```powershell
git add src/YoloSafe.Core tests/YoloSafe.Core.Tests
git commit -m "feat: add core detection contracts"
```

## Task 3: Detection Association and Replaceable Behavior Strategies

**Files:**
- Create: `src/YoloSafe.Core/Services/DetectionAssociator.cs`
- Create: `src/YoloSafe.Core/Strategies/ProximityStrategy.cs`, `src/YoloSafe.Core/Strategies/HeadCoverageStrategy.cs`, `src/YoloSafe.Core/Strategies/DisabledStrategy.cs`
- Test: `tests/YoloSafe.Core.Tests/Services/DetectionAssociatorTests.cs`
- Test: `tests/YoloSafe.Core.Tests/Strategies/ProximityStrategyTests.cs`, `tests/YoloSafe.Core.Tests/Strategies/HeadCoverageStrategyTests.cs`

**Interfaces:**
- Consumes: `Detection`, `TrackedPerson`, `StrategyProfile`, `NormalizedPolygon`.
- Produces: `DetectionAssociator.AssignPhones(...)`, `AssignHeadwear(...)`; concrete `IBehaviorStrategy` implementations.

- [ ] **Step 1: Write failing phone ambiguity and helmet unknown tests**

```csharp
[Fact]
public void PhoneBetweenTwoPeople_IsAmbiguous_WhenScoresAreTooClose()
{
    var result = associator.AssignPhones(twoNearbyPeople, [phone], minimumScoreGap: .15f);
    Assert.Empty(result.Assignments);
    Assert.Single(result.AmbiguousDetections);
}

[Fact]
public void MissingHeadEvidence_ReturnsUnknown_NotViolation()
{
    var evidence = strategy.Evaluate(Context(person, heads: [], helmets: []));
    Assert.Equal(EvidenceState.Unknown, evidence.State);
}
```

- [ ] **Step 2: Run tests and confirm failures**

Run: `dotnet test .\tests\YoloSafe.Core.Tests\YoloSafe.Core.Tests.csproj -c Release --filter "DetectionAssociatorTests|StrategyTests"`

- [ ] **Step 3: Implement deterministic association scoring**

Score phone-to-person using center containment, expanded-person containment, upper-body distance, and IoU. Sort by Track ID to break exact deterministic ties, but mark assignments ambiguous when the top-two gap is below the profile threshold.

- [ ] **Step 4: Implement `Proximity`, `HeadCoverage`, and `Disabled`**

`Proximity` returns `Candidate` only for an unambiguous assigned phone and an in-zone person. `HeadCoverage` returns `Candidate` only when a reliable assigned head has no matching helmet; no head is `Unknown`. `Disabled` always returns `Clear` with strategy metadata.

- [ ] **Step 5: Run focused and full Core tests**

Run: `dotnet test .\tests\YoloSafe.Core.Tests\YoloSafe.Core.Tests.csproj -c Release`

- [ ] **Step 6: Commit**

```powershell
git add src/YoloSafe.Core tests/YoloSafe.Core.Tests
git commit -m "feat: add configurable behavior strategies"
```

## Task 4: IoU Tracker and Alarm State Machine

**Files:**
- Create: `src/YoloSafe.Core/Services/IouObjectTracker.cs`, `src/YoloSafe.Core/Services/AlarmStateMachine.cs`
- Create: `src/YoloSafe.Core/Models/AlarmTransition.cs`
- Test: `tests/YoloSafe.Core.Tests/Services/IouObjectTrackerTests.cs`, `tests/YoloSafe.Core.Tests/Services/AlarmStateMachineTests.cs`

**Interfaces:**
- Produces: `IObjectTracker.Update(IReadOnlyList<Detection>, DateTimeOffset)`; `AlarmStateMachine.Update(int trackId, string violationType, BehaviorEvidence evidence, StrategyProfile profile, DateTimeOffset now)` returning zero or one `AlarmTransition`.

- [ ] **Step 1: Write failing controlled-clock tests**

```csharp
[Fact]
public void Candidate_EmitsExactlyOneAlarm_AfterConfiguredDuration()
{
    machine.Update(7, "Phone", Candidate(), profile, T0);
    Assert.Null(machine.Update(7, "Phone", Candidate(), profile, T0 + 1.Seconds()));
    Assert.Equal(AlarmTransitionKind.Started,
        machine.Update(7, "Phone", Candidate(), profile, T0 + 2.Seconds())!.Kind);
    Assert.Null(machine.Update(7, "Phone", Candidate(), profile, T0 + 3.Seconds()));
}
```

Also test short miss tolerance, stream `Unknown`, cooldown expiry, track expiry, and two simultaneous people.

- [ ] **Step 2: Run tests and confirm missing implementation failures**

Run: `dotnet test .\tests\YoloSafe.Core.Tests\YoloSafe.Core.Tests.csproj -c Release --filter "IouObjectTrackerTests|AlarmStateMachineTests"`

- [ ] **Step 3: Implement small deterministic tracker**

Match people by weighted IoU and predicted-center distance, keep tracks for a configurable short age, never reuse a live ID, and expose expiry so state entries can be removed. Do not implement ReID.

- [ ] **Step 4: Implement state transitions without timers or delays**

Use supplied timestamps for `Normal`, `Candidate`, `ActiveAlarm`, and `Cooling`. `Unknown` ends a candidate but does not emit a violation. Update maximum confidence and end time without inserting duplicate starts.

- [ ] **Step 5: Run all Core tests and commit**

Run: `dotnet test .\tests\YoloSafe.Core.Tests\YoloSafe.Core.Tests.csproj -c Release`

```powershell
git add src/YoloSafe.Core tests/YoloSafe.Core.Tests
git commit -m "feat: add tracking and alarm state machine"
```

## Task 5: SQLite Schema, Configuration, Alarm History, and Audit

**Files:**
- Create: `src/YoloSafe.Infrastructure/Paths/AppPaths.cs`
- Create: `src/YoloSafe.Infrastructure/Persistence/SqliteDatabase.cs`, `src/YoloSafe.Infrastructure/Persistence/SchemaMigrator.cs`
- Create: `src/YoloSafe.Infrastructure/Persistence/AlarmRepository.cs`, `src/YoloSafe.Infrastructure/Persistence/ConfigurationRepository.cs`
- Create: `src/YoloSafe.Core/Abstractions/IAlarmRepository.cs`, `src/YoloSafe.Core/Abstractions/IConfigurationRepository.cs`
- Test: `tests/YoloSafe.Infrastructure.Tests/Persistence/SchemaMigratorTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Persistence/AlarmRepositoryTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Persistence/ConfigurationRepositoryTests.cs`

**Interfaces:**
- Produces: `SqliteDatabase.OpenAsync`; `AlarmRepository.InsertAsync`, `UpdateEndAsync`, `SearchAsync`, `CountAsync`, `SetDispositionAsync`; configuration CRUD and audit methods.

- [ ] **Step 1: Write failing temporary-database tests**

Test foreign keys, WAL, idempotent migration, alarm insert/query with matching filters, page boundaries, disposition audit, one-active-model-per-purpose, and storage of normalized zone JSON.

```csharp
[Fact]
public async Task SearchAndCount_UseIdenticalFilters()
{
    await SeedAsync(phoneUnhandled, helmetConfirmed, phoneConfirmed);
    var filter = new AlarmFilter(ViolationType: "Phone", Disposition: AlarmDisposition.Confirmed);
    Assert.Single(await repository.SearchAsync(filter, page: 1, pageSize: 20));
    Assert.Equal(1, await repository.CountAsync(filter));
}
```

- [ ] **Step 2: Run tests and confirm missing repository failures**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "Persistence"`

- [ ] **Step 3: Implement schema v1 and migrations**

Create the six tables from the design, `SchemaVersions`, foreign keys, and indexes on trigger time/source/type/disposition. Initialize WAL once. All query values are parameters; multi-statement writes use explicit transactions.

- [ ] **Step 4: Implement repositories and encrypted-secret boundary**

Repositories accept cancellation tokens, map in focused private methods, and return immutable records. Audit records replace sensitive old/new values with `***CHANGED***`.

- [ ] **Step 5: Run Infrastructure tests and commit**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release`

```powershell
git add src/YoloSafe.Core src/YoloSafe.Infrastructure tests/YoloSafe.Infrastructure.Tests
git commit -m "feat: add SQLite configuration and alarm storage"
```

## Task 6: Model Package Validation, DPAPI, and Offline Acquisition Tools

**Files:**
- Create: `src/YoloSafe.Infrastructure/Inference/ModelManifest.cs`, `src/YoloSafe.Infrastructure/Inference/ModelPackageService.cs`
- Create: `src/YoloSafe.Infrastructure/Security/DpapiSecretProtector.cs`
- Create: `tools/model-preparation/Get-PermissiveModels.ps1`, `tools/model-preparation/New-ModelManifest.ps1`
- Create: `docs/model-sources.md`, `models/README.md`
- Test: `tests/YoloSafe.Infrastructure.Tests/Inference/ModelPackageServiceTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Security/DpapiSecretProtectorTests.cs`

**Interfaces:**
- Produces: `ModelPackageService.ValidateAsync`, `ImportAsync`, `ActivateAsync`, `RollbackAsync`; `ISecretProtector.Protect/Unprotect`.

- [ ] **Step 1: Write failing validation and path-traversal tests**

```csharp
[Theory]
[InlineData("../outside.onnx")]
[InlineData("C:\\outside.onnx")]
public async Task Validate_RejectsModelPathOutsidePackage(string path)
{
    var result = await service.ValidateAsync(PackageWithModelPath(path));
    Assert.Contains(result.Errors, x => x.Code == "MODEL_PATH_OUTSIDE_PACKAGE");
}
```

Also verify SHA mismatch, missing license, unknown decoder, duplicate purpose, baseline status, and DPAPI round trip without logging plaintext.

- [ ] **Step 2: Run focused tests and observe failures**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "ModelPackageServiceTests|DpapiSecretProtectorTests"`

- [ ] **Step 3: Implement safe staged import and atomic activation**

Copy into a random staging directory below `Data/Models`, validate every resolved path stays inside staging, compute SHA-256, inspect ONNX input/output metadata, then move to a versioned final directory and update SQLite in one activation transaction. Preserve the previous active package for rollback.

- [ ] **Step 4: Implement explicit acquisition scripts and source ledger**

`Get-PermissiveModels.ps1` downloads only URLs and expected hashes recorded in `docs/model-sources.md`, refuses blank hashes, and never runs on the production machine. The ledger records source, repository commit/release, code license, weight license, dataset caveats, decoder, and validation status. If a helmet weight's redistribution permission cannot be confirmed, the script must stop and instruct the developer to train/export from the approved dataset; it must not substitute an unreviewed community weight.

- [ ] **Step 5: Run tests and script syntax validation**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release`

Run: `Get-Command .\tools\model-preparation\Get-PermissiveModels.ps1 -Syntax`

- [ ] **Step 6: Commit**

```powershell
git add src/YoloSafe.Infrastructure src/YoloSafe.Core tests tools models/README.md docs/model-sources.md
git commit -m "feat: add secure offline model packages"
```

## Task 7: ONNX Runtime Sessions, Preprocessing, and YOLOX Decoder

**Files:**
- Create: `src/YoloSafe.Infrastructure/Inference/OnnxDetectionModel.cs`, `src/YoloSafe.Infrastructure/Inference/InferenceSessionFactory.cs`
- Create: `src/YoloSafe.Infrastructure/Inference/ImageTensorPreprocessor.cs`, `src/YoloSafe.Infrastructure/Inference/Decoders/YoloXDecoder.cs`
- Create: `src/YoloSafe.Infrastructure/Inference/InferenceHealth.cs`
- Test: `tests/YoloSafe.Infrastructure.Tests/Inference/ImageTensorPreprocessorTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Inference/YoloXDecoderTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Inference/InferenceSessionFactoryTests.cs`
- Test asset: `tests/YoloSafe.Infrastructure.Tests/Assets/yolox-decoder-output.json`

**Interfaces:**
- Consumes: activated `ModelManifest`, pixel buffer, `InferenceOptions`.
- Produces: `OnnxDetectionModel.DetectAsync(VideoFrame, CancellationToken)` and observable `InferenceHealth(Device, IsFallback, Reason, Latency)`.

- [ ] **Step 1: Write failing tensor/letterbox/decoder tests**

```csharp
[Fact]
public void Letterbox_RoundTripsBoxToOriginalCoordinates()
{
    var map = LetterboxMap.Create(sourceWidth: 1920, sourceHeight: 1080, targetWidth: 640, targetHeight: 640);
    AssertRectClose(new NormalizedRect(.25,.2,.1,.3), map.ToSource(map.ToModel(new(.25,.2,.1,.3))));
}
```

Use a recorded numeric output fixture to assert class IDs, confidence multiplication, NMS, and normalized boxes.

- [ ] **Step 2: Run tests and observe failures**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "Preprocessor|YoloXDecoder|InferenceSessionFactory"`

- [ ] **Step 3: Implement preprocessing and manifest-selected decoder**

Use pooled contiguous RGB float memory, manifest normalization/channel order, letterboxing, output shape validation, class-aware NMS, and cancellation between stages. Reject a runtime output shape that differs from the manifest contract.

- [ ] **Step 4: Implement GPU/CPU session factory**

For `Auto` and `Cuda`, attempt CUDA first; dispose the failed options/session before CPU fallback. Return a health record with the exception category but no sensitive filesystem data. `Cpu` never probes CUDA.

- [ ] **Step 5: Run tests plus an optional real-model contract test**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release`

If `models/dev/person-phone` exists, run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter Category=ModelContract`

Expected: deterministic decoder tests always pass; real-model test reports skipped only when the reviewed model is absent.

- [ ] **Step 6: Commit**

```powershell
git add src/YoloSafe.Infrastructure tests/YoloSafe.Infrastructure.Tests
git commit -m "feat: add ONNX detection runtime"
```

## Task 8: Video Sources, Latest-Frame Backpressure, and Reconnect Semantics

**Files:**
- Create: `src/YoloSafe.Infrastructure/Video/VideoFrame.cs`, `src/YoloSafe.Infrastructure/Video/IVideoSource.cs`
- Create: `src/YoloSafe.Infrastructure/Video/OpenCvVideoSource.cs`, `src/YoloSafe.Infrastructure/Video/VideoSourceFactory.cs`
- Create: `src/YoloSafe.Infrastructure/Video/LatestFrameBuffer.cs`, `src/YoloSafe.Infrastructure/Video/ReconnectPolicy.cs`
- Test: `tests/YoloSafe.Infrastructure.Tests/Video/LatestFrameBufferTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Video/ReconnectPolicyTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Video/LocalFileVideoSourceTests.cs`
- Test asset generator: `tests/YoloSafe.Infrastructure.Tests/Video/TestVideoFactory.cs`

**Interfaces:**
- Produces: `IVideoSource.StartAsync`, `Frames`, `StopAsync`, `StatusChanged`; `LatestFrameBuffer.Publish` and `ReadLatestAsync`.

- [ ] **Step 1: Write failing overwrite and end-of-file tests**

```csharp
[Fact]
public async Task Buffer_DropsUnconsumedFrame_AndReturnsNewest()
{
    buffer.Publish(Frame(1));
    buffer.Publish(Frame(2));
    using var latest = await buffer.ReadLatestAsync(default);
    Assert.Equal(2, latest.Id);
    Assert.Equal(1, buffer.DroppedFrames);
}
```

Generate a tiny local AVI/MP4 at test runtime and assert file completion is `Completed`, not `Reconnecting`.

- [ ] **Step 2: Run tests and confirm failures**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "Video"`

- [ ] **Step 3: Implement disposable frames and backend selection**

RTSP/file use the dynamically linked FFmpeg backend; USB attempts Media Foundation then DirectShow. `VideoFrame` owns its pixel buffer and has explicit disposal. The preview consumer receives a frozen/copy-safe representation; replacing the inference slot disposes the dropped frame. The publish step must prove FFmpeg remains a separately replaceable DLL rather than a static part of an application binary.

- [ ] **Step 4: Implement source-specific recovery**

RTSP uses capped exponential retry; USB re-enumerates the configured device; local file emits completion and stops. Every transition emits a typed status with user-facing detail.

- [ ] **Step 5: Run tests and commit**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release`

```powershell
git add src/YoloSafe.Infrastructure tests/YoloSafe.Infrastructure.Tests
git commit -m "feat: add resilient video sources"
```

## Task 9: Snapshot Storage, Retention, Sound, and Detection Pipeline

**Files:**
- Create: `src/YoloSafe.Infrastructure/Storage/SnapshotStore.cs`, `src/YoloSafe.Infrastructure/Storage/RetentionService.cs`
- Create: `src/YoloSafe.Infrastructure/Alerts/SoundAlarmSink.cs`
- Create: `src/YoloSafe.Infrastructure/Pipeline/DetectionPipeline.cs`, `src/YoloSafe.Infrastructure/Pipeline/PipelineMetrics.cs`
- Test: `tests/YoloSafe.Infrastructure.Tests/Storage/SnapshotStoreTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Storage/RetentionServiceTests.cs`
- Test: `tests/YoloSafe.Infrastructure.Tests/Pipeline/DetectionPipelineTests.cs`

**Interfaces:**
- Consumes: video source, latest-frame buffer, two `IDetectionModel` instances, tracker, strategy registry, state machine, repository, snapshot store, alarm sink.
- Produces: `DetectionPipeline.StartAsync/StopAsync`, preview frames, overlays, alarms, health, and metrics events.

- [ ] **Step 1: Write failing end-to-end fake-pipeline test**

```csharp
[Fact]
public async Task SustainedPhoneEvidence_PersistsOneAlarmAndOneSnapshot()
{
    await pipeline.RunFramesAsync(FakeFrames.At(T0, T0 + 1.Seconds(), T0 + 2.Seconds(), T0 + 3.Seconds()));
    Assert.Single(repository.Inserted);
    Assert.Single(snapshotStore.Saved);
    Assert.Equal(1, alarmSink.PlayCount);
}
```

Also test inference lag drops frames, stale overlays are not published, stream failure yields Unknown, screenshot failure marks evidence failure, and stop disposes every fake resource.

- [ ] **Step 2: Run tests and observe failures**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "Pipeline|Snapshot|Retention"`

- [ ] **Step 3: Implement sequential two-model pipeline and metrics**

For each sampled frame, run person/phone then helmet, associate, track, evaluate strategies, update state, and publish one immutable UI update. Measure preview FPS, inference FPS, average/p95 latency, dropped frames, queue depth (0/1), and end-to-end age.

- [ ] **Step 4: Implement evidence persistence and 90-day cleanup**

Write snapshots to `Data/Snapshots/yyyy/MM/dd`, persist relative paths and parameter/model snapshots, and mark partial evidence failure explicitly. Retention deletes eligible database rows and their files safely; missing files are recorded and do not abort remaining cleanup.

- [ ] **Step 5: Run all non-UI tests and commit**

Run: `dotnet test .\tests\YoloSafe.Core.Tests\YoloSafe.Core.Tests.csproj -c Release`

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release`

```powershell
git add src/YoloSafe.Infrastructure tests/YoloSafe.Infrastructure.Tests
git commit -m "feat: add real-time detection pipeline"
```

## Task 10: Live Monitor MVVM and Zone Editor

**Files:**
- Create: `src/YoloSafe.App/ViewModels/MainViewModel.cs`, `src/YoloSafe.App/ViewModels/LiveMonitorViewModel.cs`, `src/YoloSafe.App/ViewModels/ZoneEditorViewModel.cs`
- Create: `src/YoloSafe.App/Views/LiveMonitorView.xaml`, `src/YoloSafe.App/Views/ZoneEditorDialog.xaml`
- Create: `src/YoloSafe.App/Controls/VideoOverlayControl.cs`, `src/YoloSafe.App/Converters/StatusToBrushConverter.cs`
- Modify: `src/YoloSafe.App/Views/MainWindow.xaml`
- Test: `tests/YoloSafe.App.Tests/ViewModels/LiveMonitorViewModelTests.cs`, `tests/YoloSafe.App.Tests/ViewModels/ZoneEditorViewModelTests.cs`

**Interfaces:**
- Consumes: pipeline events and configuration repository.
- Produces: async start/stop commands, current frame/overlays, alert cards, health labels, and normalized zone editing commands.

- [ ] **Step 1: Write failing ViewModel tests**

Test command enablement, no duplicate start, dispatcher marshaling abstraction, latest 100 live cards, persistent degraded-device banner, and zone add/move/delete/save with normalized coordinates.

- [ ] **Step 2: Run tests and observe failures**

Run: `dotnet test .\tests\YoloSafe.App.Tests\YoloSafe.App.Tests.csproj -c Release --filter "LiveMonitor|ZoneEditor"`

- [ ] **Step 3: Implement ViewModels with CommunityToolkit.Mvvm**

Use `[ObservableProperty]`, `[RelayCommand]`, async cancellation, and `IUiDispatcher`. Commands update `CanExecute` whenever running/busy state changes. Do not expose OpenCV `Mat` to bindings.

- [ ] **Step 4: Implement the confirmed left-video/right-alert UI**

Show source name/protocol/resolution, preview and inference FPS, current execution provider, model health, latency, dropped frames, candidate countdown, active alarms, and persistent failure banners. Overlay boxes and zones scale with the rendered video viewport including letterboxing.

- [ ] **Step 5: Run tests and Release build**

Run: `dotnet test .\tests\YoloSafe.App.Tests\YoloSafe.App.Tests.csproj -c Release`

Run: `dotnet build .\src\YoloSafe.App\YoloSafe.App.csproj -c Release --no-restore`

- [ ] **Step 6: Commit**

```powershell
git add src/YoloSafe.App tests/YoloSafe.App.Tests
git commit -m "feat: add live monitoring interface"
```

## Task 11: Alarm History, Settings, Model Import, and Configuration Audit UI

**Files:**
- Create: `src/YoloSafe.App/ViewModels/AlarmHistoryViewModel.cs`, `src/YoloSafe.App/ViewModels/SettingsViewModel.cs`
- Create: `src/YoloSafe.App/Views/AlarmHistoryView.xaml`, `src/YoloSafe.App/Views/SettingsView.xaml`
- Create: `src/YoloSafe.App/Views/ModelImportDialog.xaml`, `src/YoloSafe.App/ViewModels/ModelImportViewModel.cs`
- Modify: `src/YoloSafe.App/ViewModels/MainViewModel.cs`, `src/YoloSafe.App/Views/MainWindow.xaml`
- Test: `tests/YoloSafe.App.Tests/ViewModels/AlarmHistoryViewModelTests.cs`, `tests/YoloSafe.App.Tests/ViewModels/SettingsViewModelTests.cs`, `tests/YoloSafe.App.Tests/ViewModels/ModelImportViewModelTests.cs`

**Interfaces:**
- Consumes: alarm/config repositories, secret protector, video source factory, model package service.
- Produces: paged history filters/dispositions; validated video/model/strategy/storage settings; import and rollback commands.

- [ ] **Step 1: Write failing pagination, validation, and redaction tests**

Test identical Search/Count filters, last-page correction after disposition changes, RTSP test connection cancellation, no plaintext password in ViewModel/audit output, invalid strategy rejection, model import error presentation, and rollback confirmation.

- [ ] **Step 2: Run tests and observe failures**

Run: `dotnet test .\tests\YoloSafe.App.Tests\YoloSafe.App.Tests.csproj -c Release --filter "AlarmHistory|Settings|ModelImport"`

- [ ] **Step 3: Implement history with database pagination**

Use 20/50/100 page sizes, filters from the specification, an evidence detail pane, and dispositions `未处理/已确认/误报`. Preserve automatic result separately from human disposition.

- [ ] **Step 4: Implement settings and model workflow**

Group source, zones, models/device, strategies, alarm/storage. Save validated changes transactionally and refresh live services only after repository success. Import displays source/license/hash/validation state before activation; baseline models remain visibly marked “仅验证”.

- [ ] **Step 5: Run UI tests and build**

Run: `dotnet test .\tests\YoloSafe.App.Tests\YoloSafe.App.Tests.csproj -c Release`

Run: `dotnet build .\YoloSafe.sln -c Release --no-restore`

- [ ] **Step 6: Commit**

```powershell
git add src/YoloSafe.App tests/YoloSafe.App.Tests
git commit -m "feat: add alarm history and settings"
```

## Task 12: Startup Composition, Logging, Graceful Shutdown, and Health States

**Files:**
- Modify: `src/YoloSafe.App/App.xaml.cs`
- Create: `src/YoloSafe.App/Bootstrap/AppBootstrapper.cs`, `src/YoloSafe.App/Bootstrap/AppConfiguration.cs`
- Create: `src/YoloSafe.App/appsettings.json`, `src/YoloSafe.App/NLog.config`
- Create: `src/YoloSafe.Infrastructure/Health/SystemHealthService.cs`
- Test: `tests/YoloSafe.App.Tests/Bootstrap/AppBootstrapperTests.cs`, `tests/YoloSafe.Infrastructure.Tests/Health/SystemHealthServiceTests.cs`

**Interfaces:**
- Produces: ordered startup and reverse-order async shutdown; aggregated model/video/database/storage health.

- [ ] **Step 1: Write failing startup-order and shutdown tests**

```csharp
[Fact]
public async Task Start_InitializesDatabaseBeforeCreatingMainViewModel()
{
    await bootstrapper.StartAsync(default);
    Assert.Equal(["paths", "schema", "repositories", "models", "viewmodels", "window"], recorder.Events);
}
```

Also verify a corrupt model disables detection but permits preview/settings, fatal schema failure prevents the main window, and shutdown stops capture before disposing inference.

- [ ] **Step 2: Run tests and observe failures**

Run: `dotnet test .\tests\YoloSafe.App.Tests\YoloSafe.App.Tests.csproj -c Release --filter "Bootstrap"`

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "SystemHealth"`

- [ ] **Step 3: Implement startup and NLog configuration**

Load executable-adjacent config, resolve directories, configure logging, migrate schema, construct repositories/services/ViewModels, then show the window. Redact RTSP credentials and cap rolling logs by size/day.

- [ ] **Step 4: Implement coordinated shutdown and health recovery**

Stop new frames, cancel and await pipeline tasks, dispose video and inference, flush pending repository/log work, then exit. Health service retries database/storage checks without claiming recovered until an actual write probe succeeds.

- [ ] **Step 5: Run full tests and build; commit**

Run: `dotnet test .\YoloSafe.sln -c Release --no-restore`

Run: `dotnet build .\YoloSafe.sln -c Release --no-restore`

```powershell
git add src tests
git commit -m "feat: compose production application lifecycle"
```

## Task 13: Offline Publish, Automated Verification, and Operator Documentation

**Files:**
- Create: `scripts/verify.ps1`
- Create: `docs/operator-guide.md`, `docs/deployment-guide.md`, `THIRD-PARTY-NOTICES.md`
- Modify: `src/YoloSafe.App/YoloSafe.App.csproj`, `README.md`
- Test: `tests/YoloSafe.Infrastructure.Tests/Publishing/OfflineLayoutTests.cs`

**Interfaces:**
- Consumes: completed solution and reviewed local model packages.
- Produces: `artifacts/publish/win-x64/`, verification report, third-party/model ledger, operator/deployment instructions.

- [ ] **Step 1: Write failing publish-layout test**

Assert publish output contains executable, managed/native runtime dependencies, theme/config, database migration metadata, model README/manifest/license files, but no test binaries, plaintext credentials, development cache, or production captures.

- [ ] **Step 2: Run test and observe missing publish assets**

Run: `dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "OfflineLayoutTests"`

- [ ] **Step 3: Implement `scripts/verify.ps1`**

The script runs formatting verification, restore (unless `-Offline`), full tests, Release build, `dotnet list package --vulnerable --include-transitive`, publish to a clean `artifacts/publish/win-x64`, model manifest/hash checks, and publish-layout tests. It writes a timestamped text report and returns non-zero on any failure.

- [ ] **Step 4: Document exact operator and deployment workflows**

Include adding/testing RTSP/USB/file sources, drawing zones, importing/rolling back models, choosing Auto/CUDA/CPU, interpreting Candidate/Alarm/Unknown, disposing alarms, storage cleanup, offline installation, logs, backup, and known model limitations. Explicitly state that the baseline phone label is “疑似使用手机”. Document the LGPL FFmpeg DLL replacement path and the exact corresponding-source URL/version.

- [ ] **Step 5: Run fresh verification and publish**

Run: `.\scripts\verify.ps1`

Expected: all tests PASS, Release build has zero errors, vulnerability audit is reviewed, model validation reports the actual local status, and publish-layout test passes.

- [ ] **Step 6: Commit**

```powershell
git add scripts docs README.md THIRD-PARTY-NOTICES.md src/YoloSafe.App tests/YoloSafe.Infrastructure.Tests
git commit -m "docs: add offline deployment and verification"
```

## Task 14: Manual Runtime, Visual QA, and Production Readiness Report

**Files:**
- Create: `docs/verification/2026-08-12-runtime-verification.md`
- Modify only if defects are found: relevant source/test files from Tasks 1–13

**Interfaces:**
- Consumes: published application, test video, available RTSP/USB hardware, reviewed model packages.
- Produces: evidence-backed final verification report separating passed, failed, skipped, and site-model validation items.

- [ ] **Step 1: Run the published application with a local test video**

Verify video preview, detection overlay freshness, zone filtering, candidate countdown, one alarm after duration, sound, screenshot, SQLite history, disposition, and restart persistence. Record exact model hashes and measured FPS/latency.

- [ ] **Step 2: Exercise fault recovery**

Use a bad RTSP address, unavailable USB device, corrupt copy of a model package, forced CUDA failure, read-only snapshot directory, and unavailable database path. Confirm the visible statuses match the design and no case becomes a false violation.

- [ ] **Step 3: Perform WPF visual/accessibility QA**

Inspect 1920×1080 and the minimum supported window size; test ComboBox popup, CheckBox, DataGrid selection, status tags, dialogs, keyboard focus/tab order, disabled controls, wrapping/tooltips, and DPI scaling. Capture screenshots in the verification report only when they contain no sensitive site data.

- [ ] **Step 4: Run RTSP and USB smoke tests when hardware exists**

Record exact source type and result. If hardware is absent, mark each item `SKIPPED — hardware unavailable`; do not claim pass.

- [ ] **Step 5: Run fresh final commands**

Run: `git status --short`

Run: `.\scripts\verify.ps1 -Offline`

Run: `dotnet test .\YoloSafe.sln -c Release --no-restore`

Run: `dotnet build .\YoloSafe.sln -c Release --no-restore -p:UseAppHost=false -p:OutDir="$env:TEMP\yolo-safe-final-build\"`

Expected: clean worktree before report changes; all automatable checks pass; hardware/site-data gates are reported honestly.

- [ ] **Step 6: Commit verification evidence and fixes**

```powershell
git add src tests docs/verification scripts
git commit -m "test: verify YOLO Safe release"
```

## Final Review Gates

After Task 14:

1. Invoke `superpowers:requesting-code-review` for a specification-compliance review and a code-quality review.
2. Fix every confirmed High/Medium issue with a new failing regression test first; rerun the affected suite and commit.
3. Invoke `superpowers:verification-before-completion` and run fresh full tests, Release build, offline verification, Git status, and publish-layout checks.
4. Invoke `superpowers:finishing-a-development-branch` only after all required checks pass, then present integration choices without deleting work.
