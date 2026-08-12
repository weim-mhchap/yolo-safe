using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace YoloSafe.Infrastructure.Inference;

/// <summary>Validates the two manually deployed model directories without mutating them.</summary>
public sealed class FixedModelLoader
{
    private static readonly IReadOnlyDictionary<string, string> PurposeDirectories =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["PersonPhone"] = "PersonPhone",
            ["SafetyHelmet"] = "SafetyHelmet"
        };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IOnnxModelInspector _inspector;

    public FixedModelLoader(IOnnxModelInspector? inspector = null) =>
        _inspector = inspector ?? new OnnxModelInspector();

    public static string ResolveModelRoot(string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new ArgumentException("A model root is required.", nameof(configuredPath));
        }

        return Path.IsPathRooted(configuredPath)
            ? Path.GetFullPath(configuredPath)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));
    }

    public async Task<FixedModelLoadResult> LoadAsync(
        string modelRoot,
        string purpose,
        CancellationToken cancellationToken = default)
    {
        var errors = new List<ModelValidationError>();
        if (!PurposeDirectories.TryGetValue(purpose ?? string.Empty, out var directoryName))
        {
            errors.Add(new("PURPOSE_UNSUPPORTED", "Only PersonPhone and SafetyHelmet model purposes are supported."));
            return Invalid(errors);
        }

        string root;
        try
        {
            root = ResolveModelRoot(modelRoot);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            errors.Add(new("MODEL_ROOT_INVALID", "The configured model root is invalid."));
            return Invalid(errors);
        }

        var packageDirectory = Path.GetFullPath(Path.Combine(root, directoryName));
        if (!IsContained(root, packageDirectory) || !Directory.Exists(packageDirectory))
        {
            errors.Add(new("MODEL_DIRECTORY_MISSING", $"The fixed model directory '{directoryName}' is missing."));
            return Invalid(errors);
        }

        var manifestPath = Path.Combine(packageDirectory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            errors.Add(new("FILE_MISSING", "Required model file 'manifest.json' is missing."));
            return Invalid(errors);
        }

        FixedModelManifest? manifest;
        try
        {
            await using var stream = File.OpenRead(manifestPath);
            manifest = await JsonSerializer.DeserializeAsync<FixedModelManifest>(stream, JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            errors.Add(new("MANIFEST_INVALID", "manifest.json is not valid JSON."));
            return Invalid(errors);
        }
        catch (IOException)
        {
            errors.Add(new("MANIFEST_UNREADABLE", "manifest.json could not be read."));
            return Invalid(errors);
        }

        if (manifest is null)
        {
            errors.Add(new("MANIFEST_INVALID", "manifest.json is empty."));
            return Invalid(errors);
        }

        ValidateManifest(manifest, purpose!, errors);

        var modelPath = ResolveReferencedFile(root, packageDirectory, manifest.ModelFile, "model.onnx", errors);
        var labelsPath = ResolveReferencedFile(root, packageDirectory, manifest.LabelsFile, "labels.txt", errors);
        var licensePath = ResolveReferencedFile(root, packageDirectory, manifest.LicenseFile, "LICENSE.txt", errors);
        if (errors.Count > 0 || modelPath is null || labelsPath is null || licensePath is null)
        {
            return Invalid(errors);
        }

        cancellationToken.ThrowIfCancellationRequested();
        string actualHash;
        await using (var modelStream = File.OpenRead(modelPath))
        {
            actualHash = Convert.ToHexString(await SHA256.HashDataAsync(modelStream, cancellationToken)).ToLowerInvariant();
        }
        if (!string.Equals(actualHash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new("SHA256_MISMATCH", "model.onnx does not match the SHA-256 recorded in manifest.json."));
        }

        var labels = (await File.ReadAllLinesAsync(labelsPath, cancellationToken))
            .Select(label => label.Trim())
            .Where(label => label.Length > 0)
            .ToArray();
        if (labels.Length == 0)
        {
            errors.Add(new("LABELS_EMPTY", "labels.txt must contain at least one non-empty label."));
        }

        var licenseText = await File.ReadAllTextAsync(licensePath, cancellationToken);
        if (string.IsNullOrWhiteSpace(licenseText))
        {
            errors.Add(new("LICENSE_EMPTY", "LICENSE.txt must contain reviewed license text."));
        }

        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        OnnxModelMetadata metadata;
        try
        {
            metadata = await _inspector.InspectAsync(modelPath, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            errors.Add(new("ONNX_INSPECTION_FAILED", $"ONNX Runtime could not inspect the model ({exception.GetType().Name})."));
            return Invalid(errors);
        }

        ValidateMetadata(manifest, metadata, labels.Length, errors);
        return errors.Count == 0
            ? new FixedModelLoadResult(
                new FixedModelDescriptor(manifest, modelPath, labelsPath, licensePath, labels, licenseText, metadata),
                Array.Empty<ModelValidationError>())
            : Invalid(errors);
    }

    private static FixedModelLoadResult Invalid(List<ModelValidationError> errors) =>
        new(null, errors.ToArray());

    private static void ValidateManifest(
        FixedModelManifest manifest,
        string expectedPurpose,
        ICollection<ModelValidationError> errors)
    {
        Require(manifest.Purpose, "purpose", errors);
        Require(manifest.Name, "name", errors);
        Require(manifest.Version, "version", errors);
        Require(manifest.ModelFile, "modelFile", errors);
        Require(manifest.LabelsFile, "labelsFile", errors);
        Require(manifest.LicenseFile, "licenseFile", errors);
        Require(manifest.ValidationStatus, "validationStatus", errors);
        Require(manifest.Source, "source", errors);

        if (!string.Equals(manifest.Purpose, expectedPurpose, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new("MANIFEST_PURPOSE_MISMATCH", "The manifest purpose does not match its fixed directory."));
        }
        if (manifest.Sha256.Length != 64 || !manifest.Sha256.All(Uri.IsHexDigit))
        {
            errors.Add(new("MANIFEST_SHA256_INVALID", "The manifest SHA-256 must contain 64 hexadecimal characters."));
        }
        if (!string.Equals(manifest.Decoder, "YOLOX", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(manifest.Decoder, "YOLOS", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(manifest.Decoder, "YOLO26", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new("DECODER_UNSUPPORTED", "Only YOLOX, YOLOS, and YOLO26 decoders are supported."));
        }
        if (manifest.Input is null || manifest.Input.Width <= 0 || manifest.Input.Height <= 0 ||
            string.IsNullOrWhiteSpace(manifest.Input.Name) ||
            !string.Equals(manifest.Input.Layout, "NCHW", StringComparison.OrdinalIgnoreCase) ||
            !(string.Equals(manifest.Input.ColorOrder, "RGB", StringComparison.OrdinalIgnoreCase) ||
              string.Equals(manifest.Input.ColorOrder, "BGR", StringComparison.OrdinalIgnoreCase)) ||
            manifest.Input.Mean.Length != 3 || manifest.Input.Std.Length != 3 ||
            manifest.Input.Std.Any(value => !float.IsFinite(value) || value == 0) ||
            !float.IsFinite(manifest.Input.Scale))
        {
            errors.Add(new("MANIFEST_INPUT_INVALID", "The manifest input contract must define a finite NCHW RGB/BGR tensor contract."));
        }
        if (manifest.Output is null || string.IsNullOrWhiteSpace(manifest.Output.Name) ||
            manifest.Output.Dimensions.Length == 0 ||
            (string.Equals(manifest.Decoder, "YOLOX", StringComparison.OrdinalIgnoreCase) &&
             (manifest.Output.Strides.Length == 0 || manifest.Output.Strides.Any(stride => stride <= 0))))
        {
            errors.Add(new("MANIFEST_OUTPUT_INVALID", "The manifest output contract must define dimensions and positive YOLOX strides."));
        }
    }

    private static void Require(string? value, string field, ICollection<ModelValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new("MANIFEST_FIELD_MISSING", $"Manifest field '{field}' is required."));
        }
    }

    private static string? ResolveReferencedFile(
        string root,
        string packageDirectory,
        string configuredPath,
        string displayName,
        ICollection<ModelValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return null;
        }

        string resolved;
        try
        {
            resolved = Path.GetFullPath(Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(packageDirectory, configuredPath));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            errors.Add(new("MODEL_PATH_INVALID", $"The path for '{displayName}' is invalid."));
            return null;
        }

        if (!IsContained(packageDirectory, resolved))
        {
            var escapedRoot = !IsContained(root, resolved);
            errors.Add(escapedRoot
                ? new("PATH_OUTSIDE_MODEL_ROOT", $"The path for '{displayName}' escapes the configured model root.")
                : new("PATH_OUTSIDE_PACKAGE_DIRECTORY", $"The path for '{displayName}' escapes the selected model package directory."));
            return null;
        }
        if (!File.Exists(resolved))
        {
            errors.Add(new("FILE_MISSING", $"Required model file '{Path.GetFileName(configuredPath)}' is missing."));
            return null;
        }
        return resolved;
    }

    private static bool IsContained(string root, string candidate)
    {
        var canonicalRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var canonicalCandidate = Path.GetFullPath(candidate);
        return canonicalCandidate.StartsWith(canonicalRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static void ValidateMetadata(
        FixedModelManifest manifest,
        OnnxModelMetadata metadata,
        int labelCount,
        ICollection<ModelValidationError> errors)
    {
        var expectedInput = new[] { 1, 3, manifest.Input.Height, manifest.Input.Width };
        if (!string.Equals(metadata.Input.Name, manifest.Input.Name, StringComparison.Ordinal) ||
            metadata.Input.ElementType != TensorElementType.Float ||
            !DimensionsMatch(expectedInput, metadata.Input.Dimensions))
        {
            errors.Add(new("ONNX_INPUT_CONTRACT_MISMATCH", "The real ONNX input metadata does not match manifest.json."));
        }

        var outputDimensionsValid = DimensionsMatch(manifest.Output.Dimensions, metadata.Output.Dimensions);
        var classWidthValid = metadata.Output.Dimensions.Count == 3 &&
            (string.Equals(manifest.Decoder, "YOLO26", StringComparison.OrdinalIgnoreCase)
                ? metadata.Output.Dimensions[2] is < 0 or 6
                : metadata.Output.Dimensions[2] < 0 || metadata.Output.Dimensions[2] == labelCount + 5);
        if (!string.Equals(metadata.Output.Name, manifest.Output.Name, StringComparison.Ordinal) ||
            metadata.Output.ElementType != TensorElementType.Float ||
            !outputDimensionsValid || !classWidthValid)
        {
            errors.Add(new("ONNX_OUTPUT_CONTRACT_MISMATCH", "The real ONNX output metadata does not match manifest.json and label count."));
        }
    }

    internal static bool DimensionsMatch(IReadOnlyList<int> expected, IReadOnlyList<int> actual) =>
        expected.Count == actual.Count && expected.Zip(actual).All(pair => pair.First < 0 || pair.First == pair.Second);
}
