# Task 1 Report: Fixed ONNX Model Loader and Runtime

## Status

Complete. The application now has a read-only fixed-directory model loader and a real ONNX Runtime inference path for `PersonPhone` and `SafetyHelmet`. No model import, download, activation, rollback, pending recovery, or adversarial reparse/TOCTOU lifecycle was added. No model binary is committed.

Missing or invalid model files return structured, displayable `ModelValidationError` entries; callers can keep preview available while disabling detection. An inference model is constructed only from a valid `FixedModelDescriptor`.

## Implemented scope

- `FixedModelLoader.LoadAsync(modelRoot, purpose)` resolves relative roots from `AppContext.BaseDirectory` and maps only `PersonPhone` / `SafetyHelmet`.
- Validates lexical root containment, manifest JSON/fields, required files, SHA-256, non-empty labels/license, purpose, YOLOX decoder, tensor contract, and real ONNX Runtime metadata.
- `OnnxModelInspector` creates a real CPU `InferenceSession` and reads one input/output tensor contract.
- `ImageTensorPreprocessor` uses pooled contiguous float memory, RGB/BGR selection, normalization, NCHW layout, letterboxing, and source/model coordinate mapping.
- `YoloXDecoder` decodes raw YOLOX grids, multiplies objectness by class confidence, clips/maps boxes, and applies class-aware NMS.
- `InferenceSessionFactory` implements `Cpu`, `Cuda`, and `Auto` CUDA-first behavior with optional CPU fallback and display-safe health reasons.
- `OnnxDetectionModel` implements `IDetectionModel<RgbImageFrame>`, runs a real session, validates runtime output shape, decodes results, and records actual latency/health.
- `models/README.md` and `docs/model-sources.md` document manual replacement, manifest shape, source/license review, and the ban on committed weights.

The repository did not contain the superseded Task 6 download/import/activation implementation or tests, so there was no lifecycle code to remove. Existing Task 5 SQLite repositories and schema were left unchanged.

## TDD evidence

Baseline before changes:

```powershell
dotnet test .\YoloSafe.sln -c Release --no-restore
```

Output:

```text
YoloSafe.Core.Tests: passed 36, failed 0, skipped 0
YoloSafe.Infrastructure.Tests: passed 12, failed 0, skipped 0
```

Focused RED after adding the required tests and before production inference files existed:

```powershell
dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "FullyQualifiedName~Inference"
```

Expected failure excerpt:

```text
error CS0234: namespace 'YoloSafe.Infrastructure' does not contain 'Inference'
error CS0246: type or namespace name 'IOnnxModelInspector' could not be found
```

Focused GREEN:

```powershell
dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --filter "FullyQualifiedName~Inference"
```

Output:

```text
Passed: 23, Failed: 0, Skipped: 2, Total: 25
```

The deterministic tests include a minimal ONNX graph generated as a test fixture. ONNX Runtime opens it for metadata inspection, and a separate constant-output graph executes through the real CPU session, pooled preprocessing, and YOLOX decoder.

## Fresh final verification

Full solution tests:

```powershell
dotnet test .\YoloSafe.sln -c Release --no-restore
```

Output:

```text
YoloSafe.Core.Tests: passed 36, failed 0, skipped 0, total 36
YoloSafe.Infrastructure.Tests: passed 35, failed 0, skipped 2, total 37
```

Release build:

```powershell
dotnet build .\YoloSafe.sln -c Release --no-restore
```

Output:

```text
Build succeeded.
0 Warning(s)
0 Error(s)
```

Optional reviewed-model contracts:

```powershell
dotnet test .\tests\YoloSafe.Infrastructure.Tests\YoloSafe.Infrastructure.Tests.csproj -c Release --no-build --filter "Category=ModelContract"
```

Output:

```text
Passed: 0, Failed: 0, Skipped: 2, Total: 2
```

The two tests were explicitly skipped because reviewed local files were absent from `Models/PersonPhone` and `Models/SafetyHelmet`. No real deployment model result is claimed.

## Self-review and remaining concerns

- Scope scan found no production import/download/activation/rollback/pending/reparse lifecycle.
- `git diff --check` returned no whitespace errors (only the existing Windows LF-to-CRLF notice for `.gitignore`).
- CUDA creation and fallback behavior is covered deterministically by an injected provider configuration failure. Actual CUDA hardware was not available and is not claimed as tested.
- The runtime currently supports one-input/one-output raw YOLOX contracts only. A deployment model with a different output layout must be exported accordingly or needs a future decoder implementation.
- Task 2 must adapt its owned frame type to `RgbImageFrame`; this keeps OpenCV/native frame ownership out of Task 1.
