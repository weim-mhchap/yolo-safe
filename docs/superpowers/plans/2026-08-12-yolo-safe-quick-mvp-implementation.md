# YOLO Safe Quick MVP Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Finish the single-camera offline YOLO Safe MVP using manually copied fixed ONNX model directories, real-time RTSP/USB/file detection, WPF monitoring, SQLite alarms, and offline release verification.

**Architecture:** Keep completed Core and SQLite work. Replace the unapproved model-package lifecycle with a read-only fixed-directory loader. Then compose video, inference, rules, persistence, and WPF through a capacity-one latest-frame pipeline.

**Tech Stack:** Existing .NET 9 WPF solution and pinned packages; ONNX Runtime GPU 1.28.0; OpenCvSharp4.Windows 4.13.0.20260627; SQLite; CommunityToolkit.Mvvm; NLog; xUnit.

## Global Constraints

- Preserve reviewed Tasks 1–5 and their public contracts unless a focused adapter is required.
- Model directories are manually copied and read-only to the application; no download/import/hot activation/rollback workflow.
- Default model root is `Models` resolved from `AppContext.BaseDirectory`; only `PersonPhone` and `SafetyHelmet` subdirectories load.
- Validate manifest, containment, file existence, SHA-256, non-empty labels/license, and real ONNX metadata before session creation.
- Keep model identity (purpose/name/version/hash) in every alarm snapshot.
- Preview works when models are missing; detection is disabled with a visible reason.
- Single source: RTSP, USB, or file; capacity-one inference buffer and sequential two-model inference.
- `UNKNOWN` never becomes a violation; pipeline forwards tracker expiry into alarm-state expiry.
- Phone uses configurable Proximity; helmet uses configurable HeadCoverage; thresholds remain persisted.
- FFmpeg is allowed only as replaceable LGPL dynamic DLLs with required notices.
- No model/media binaries in Git. Hardware-dependent RTSP/USB/CUDA tests are honest PASS/FAIL/SKIPPED.

---

## Task 1: Fixed ONNX Model Loader and Runtime

**Files:**
- Remove/revert: unapproved Task 6 model import/download/activation lifecycle code and tests.
- Create: `src/YoloSafe.Infrastructure/Inference/FixedModelManifest.cs`
- Create: `src/YoloSafe.Infrastructure/Inference/FixedModelLoader.cs`
- Create: `src/YoloSafe.Infrastructure/Inference/OnnxModelInspector.cs`
- Create: `src/YoloSafe.Infrastructure/Inference/InferenceSessionFactory.cs`
- Create: `src/YoloSafe.Infrastructure/Inference/ImageTensorPreprocessor.cs`
- Create: `src/YoloSafe.Infrastructure/Inference/Decoders/YoloXDecoder.cs`
- Create: `src/YoloSafe.Infrastructure/Inference/OnnxDetectionModel.cs`
- Create: `models/README.md`, `docs/model-sources.md`
- Test: focused files under `tests/YoloSafe.Infrastructure.Tests/Inference/`

**Produces:** `FixedModelLoader.LoadAsync(modelRoot, purpose)`; real `IDetectionModel`; `InferenceHealth` with actual CPU/CUDA/fallback reason.

- [ ] Write failing tests for missing files, root escape, SHA mismatch, empty labels/license, unknown decoder, metadata mismatch, letterbox round-trip, YOLOX decode/NMS, and CUDA-to-CPU fallback.
- [ ] Run focused tests and record RED.
- [ ] Remove the unapproved import/activation/download implementation while preserving unrelated Task 5 repositories and schema behavior.
- [ ] Implement fixed-directory manifest loading and real ONNX Runtime metadata inspection.
- [ ] Implement pooled RGB preprocessing, letterbox mapping, YOLOX decoding, class-aware NMS, and CPU/CUDA session factory.
- [ ] Add optional real-model contract tests that SKIP only when reviewed local model files are absent.
- [ ] Run focused tests, full solution tests, Release build, and commit.

## Task 2: Video Sources and End-to-End Detection Pipeline

**Files:**
- Create: `src/YoloSafe.Infrastructure/Video/VideoFrame.cs`, `IVideoSource.cs`, `OpenCvVideoSource.cs`, `VideoSourceFactory.cs`, `LatestFrameBuffer.cs`, `ReconnectPolicy.cs`
- Create: `src/YoloSafe.Infrastructure/Storage/SnapshotStore.cs`, `RetentionService.cs`
- Create: `src/YoloSafe.Infrastructure/Alerts/SoundAlarmSink.cs`
- Create: `src/YoloSafe.Infrastructure/Pipeline/DetectionPipeline.cs`, `PipelineMetrics.cs`
- Test: video/storage/pipeline tests under `tests/YoloSafe.Infrastructure.Tests/`

**Produces:** source-specific status events; preview frames; immutable overlays/alarms/health; `StartAsync/StopAsync`.

- [ ] Write failing capacity-one overwrite/disposal, local EOF, reconnect, snapshot, retention, stale-overlay, one-alarm, unknown-state, and shutdown tests.
- [ ] Add the deferred contract test proving `tracker.ExpiredTrackIds` is passed to `AlarmStateMachine.ExpireTracks` each processed frame.
- [ ] Run focused tests and record RED.
- [ ] Implement RTSP/file FFmpeg and USB Media Foundation→DirectShow adapters with explicit frame ownership.
- [ ] Implement sequential person-phone then helmet processing, association, strategies, state machine, model snapshot, SQLite/screenshot/sound alarm, and metrics.
- [ ] Implement 90-day retention and partial evidence failure status.
- [ ] Run focused/full tests and Release build; commit.

## Task 3: Complete WPF Application and Lifecycle

**Files:**
- Create/modify: Views and ViewModels for live monitor, zone editor, alarm history, settings, and model status.
- Create: `src/YoloSafe.App/Bootstrap/AppBootstrapper.cs`, `AppConfiguration.cs`
- Create: `src/YoloSafe.App/appsettings.json`, `NLog.config`
- Test: `tests/YoloSafe.App.Tests/`

**Produces:** confirmed left-video/right-alarm UI; paged history; source/zone/strategy/device/storage settings; ordered startup/shutdown.

- [ ] Write failing ViewModel tests for command state, no duplicate start, dispatcher updates, paging/filter consistency, dispositions, normalized zones, fixed model status, and shutdown order.
- [ ] Run focused tests and record RED.
- [ ] Implement live monitor with preview/overlays, candidate countdown, alarms, FPS/latency/device/model health, and persistent error banners.
- [ ] Implement history pagination and dispositions; settings for source, zones, CPU/CUDA, strategies, sound and retention. Model UI is read-only status/path/hash, with no import button.
- [ ] Compose startup in order: config→paths→schema→repositories→fixed model validation→services→ViewModels→window. Missing models allow preview/settings but disable detection.
- [ ] Implement reverse-order graceful shutdown and credential-redacted NLog.
- [ ] Run App/full tests and Release WPF build; commit.

## Task 4: Offline Release, Documentation, Runtime QA, and Final Review

**Files:**
- Create: `scripts/verify.ps1`, `README.md`, `docs/operator-guide.md`, `docs/deployment-guide.md`, `THIRD-PARTY-NOTICES.md`
- Create: `docs/verification/2026-08-12-runtime-verification.md`
- Test: offline publish-layout test.

**Produces:** verified `win-x64` publish; evidence-backed report; exact manual model replacement instructions.

- [ ] Write failing publish-layout test: runtime/config/theme/notices/model directory template present; no test binaries, credentials, caches, captures, or model weights.
- [ ] Implement verification script for restore/offline mode, full tests, Release build, vulnerability listing, publish, fixed-model validation, and layout check.
- [ ] Document model folder contents, manual stop/copy/restart flow, source/zone/settings/history operations, LGPL FFmpeg replacement/source notices, logs and known model limitations.
- [ ] Run local-file end-to-end test and fault cases (missing/corrupt model, CUDA fallback, bad RTSP, storage/database failure). Record actual FPS/latency where possible.
- [ ] Perform WPF visual/accessibility QA at 1920×1080 and minimum size. Mark RTSP/USB/CUDA hardware checks SKIPPED when unavailable.
- [ ] Invoke task review, broad final code review, fix confirmed findings, and run fresh `verification-before-completion` commands.
- [ ] Commit final evidence; finish branch using `superpowers:finishing-a-development-branch`.
