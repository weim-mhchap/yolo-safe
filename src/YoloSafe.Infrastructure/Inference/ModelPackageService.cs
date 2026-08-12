using System.Security.Cryptography;
using System.Text.Json;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Infrastructure.Paths;

namespace YoloSafe.Infrastructure.Inference;

/// <summary>Validates, imports, activates, and rolls back reviewed offline model packages.</summary>
public sealed class ModelPackageService
{
    private static readonly HashSet<string> SupportedPurposes = new(StringComparer.Ordinal)
    {
        "PersonPhoneDetector",
        "HelmetDetector"
    };

    private static readonly Dictionary<string, string> SupportedDecoderContracts = new(StringComparer.Ordinal)
    {
        ["YoloX"] = "YoloX.Raw"
    };

    private static readonly HashSet<string> SupportedValidationStatuses = new(StringComparer.Ordinal)
    {
        "BaselineOnly",
        "ProductionValidated"
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly string _dataDirectory;
    private readonly string _modelsDirectory;
    private readonly IConfigurationRepository _repository;
    private readonly IOnnxModelInspector _inspector;

    public ModelPackageService(AppPaths appPaths, IConfigurationRepository repository, IOnnxModelInspector inspector)
    {
        ArgumentNullException.ThrowIfNull(appPaths);
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        _dataDirectory = Path.GetFullPath(appPaths.DataDirectory);
        _modelsDirectory = Path.Combine(_dataDirectory, "Models");
    }

    public async Task<ModelPackageValidationResult> ValidateAsync(string packageDirectory, CancellationToken cancellationToken = default)
    {
        var errors = new List<ModelPackageValidationError>();
        if (string.IsNullOrWhiteSpace(packageDirectory) || !Directory.Exists(packageDirectory))
            return Invalid(null, "PACKAGE_DIRECTORY_MISSING", "The model package directory does not exist.");

        var packageRoot = Path.GetFullPath(packageDirectory);
        var manifestPath = Path.Combine(packageRoot, "manifest.json");
        if (!File.Exists(manifestPath))
            return Invalid(null, "MANIFEST_MISSING", "manifest.json is required.");

        ModelManifest? manifest;
        try
        {
            await using var stream = File.OpenRead(manifestPath);
            manifest = await JsonSerializer.DeserializeAsync<ModelManifest>(stream, JsonOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            return Invalid(null, "MANIFEST_INVALID", exception.Message);
        }

        if (manifest is null)
            return Invalid(null, "MANIFEST_INVALID", "manifest.json did not contain a manifest.");

        if (manifest.PackageId == Guid.Empty)
            Add("PACKAGE_ID_REQUIRED", "A non-empty package ID is required.");
        if (string.IsNullOrWhiteSpace(manifest.Name))
            Add("MODEL_NAME_REQUIRED", "A model name is required.");
        if (string.IsNullOrWhiteSpace(manifest.Version))
            Add("MODEL_VERSION_REQUIRED", "A model version is required.");
        if (string.IsNullOrWhiteSpace(manifest.Purpose) || !SupportedPurposes.Contains(manifest.Purpose))
            Add("INVALID_MODEL_PURPOSE", "Purpose must identify exactly one supported detector.");
        if (!SupportedDecoderContracts.TryGetValue(manifest.Decoder ?? string.Empty, out var expectedContract))
            Add("UNKNOWN_DECODER", "The manifest decoder is not supported.");
        if (string.IsNullOrWhiteSpace(manifest.OutputContract) || !SupportedDecoderContracts.Values.Contains(manifest.OutputContract, StringComparer.Ordinal))
            Add("UNKNOWN_OUTPUT_CONTRACT", "The manifest output contract is not supported.");
        else if (expectedContract is not null && !string.Equals(expectedContract, manifest.OutputContract, StringComparison.Ordinal))
            Add("DECODER_OUTPUT_CONTRACT_MISMATCH", "The decoder and output contract are incompatible.");
        if (!SupportedValidationStatuses.Contains(manifest.ValidationStatus ?? string.Empty))
            Add("INVALID_VALIDATION_STATUS", "ValidationStatus must be BaselineOnly or ProductionValidated.");
        if (string.IsNullOrWhiteSpace(manifest.License))
            Add("LICENSE_METADATA_REQUIRED", "License metadata is required.");
        if (string.IsNullOrWhiteSpace(manifest.Source))
            Add("MODEL_SOURCE_REQUIRED", "A reviewed source is required.");
        if (string.IsNullOrWhiteSpace(manifest.Sha256))
            Add("MODEL_HASH_REQUIRED", "A SHA-256 hash is required.");
        else if (manifest.Sha256.Length != 64 || !manifest.Sha256.All(Uri.IsHexDigit))
            Add("MODEL_HASH_INVALID", "SHA-256 must contain exactly 64 hexadecimal characters.");

        var onnxPath = ResolvePackageFile(manifest.OnnxPath, "MODEL_PATH_OUTSIDE_PACKAGE", "MODEL_FILE_MISSING");
        var labelsPath = ResolvePackageFile(manifest.LabelsPath, "LABELS_PATH_OUTSIDE_PACKAGE", "LABELS_FILE_MISSING");
        var licensePath = ResolvePackageFile(manifest.LicensePath, "LICENSE_PATH_OUTSIDE_PACKAGE", "LICENSE_FILE_MISSING");

        if (onnxPath is not null && !string.IsNullOrWhiteSpace(manifest.Sha256) && manifest.Sha256.Length == 64 && manifest.Sha256.All(Uri.IsHexDigit))
        {
            await using var modelStream = File.OpenRead(onnxPath);
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(modelStream, cancellationToken).ConfigureAwait(false));
            if (!string.Equals(actualHash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                Add("MODEL_HASH_MISMATCH", "The ONNX file does not match the manifest SHA-256.");
        }

        if (labelsPath is not null)
            await ValidateLabelsAsync(labelsPath, manifest.Purpose, errors, cancellationToken).ConfigureAwait(false);

        if (onnxPath is not null && expectedContract is not null && string.Equals(expectedContract, manifest.OutputContract, StringComparison.Ordinal))
        {
            try
            {
                var metadata = await _inspector.InspectAsync(onnxPath, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(metadata.InputName, manifest.InputName, StringComparison.Ordinal) || !metadata.InputShape.SequenceEqual(manifest.InputShape ?? []))
                    Add("ONNX_INPUT_CONTRACT_MISMATCH", "Inspected ONNX input metadata does not match the manifest.");
                if (!string.Equals(metadata.OutputName, manifest.OutputName, StringComparison.Ordinal) || !metadata.OutputShape.SequenceEqual(manifest.OutputShape ?? []))
                    Add("ONNX_OUTPUT_SHAPE_MISMATCH", "Inspected ONNX output metadata does not match the manifest.");
                if (!string.Equals(metadata.OutputContract, manifest.OutputContract, StringComparison.Ordinal))
                    Add("ONNX_OUTPUT_CONTRACT_MISMATCH", "Inspected ONNX output contract does not match the manifest.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Add("ONNX_METADATA_INSPECTION_FAILED", exception.Message);
            }
        }

        return new ModelPackageValidationResult(
            manifest,
            errors.AsReadOnly(),
            errors.Count == 0 && string.Equals(manifest.ValidationStatus, "ProductionValidated", StringComparison.Ordinal));

        void Add(string code, string message) => errors.Add(new(code, message));

        string? ResolvePackageFile(string? relativePath, string outsideCode, string missingCode)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathFullyQualified(relativePath))
            {
                Add(outsideCode, "Manifest file paths must be non-empty relative paths inside the package.");
                return null;
            }

            string resolved;
            try
            {
                resolved = Path.GetFullPath(Path.Combine(packageRoot, relativePath));
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                Add(outsideCode, "The manifest contains an invalid file path.");
                return null;
            }

            if (!IsBelow(packageRoot, resolved))
            {
                Add(outsideCode, "The manifest file path resolves outside the package.");
                return null;
            }

            if (!File.Exists(resolved))
            {
                Add(missingCode, "A required package file is missing.");
                return null;
            }

            return resolved;
        }
    }

    public async Task<ImportedModelPackage> ImportAsync(string sourcePackageDirectory, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePackageDirectory) || !Directory.Exists(sourcePackageDirectory))
            throw new DirectoryNotFoundException("The source model package directory does not exist.");

        Directory.CreateDirectory(_modelsDirectory);
        var stagingRoot = Path.Combine(_modelsDirectory, ".staging");
        Directory.CreateDirectory(stagingRoot);
        var stagingDirectory = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            CopyDirectorySafely(Path.GetFullPath(sourcePackageDirectory), stagingDirectory);
            var validation = await ValidateAsync(stagingDirectory, cancellationToken).ConfigureAwait(false);
            if (!validation.IsValid || validation.Manifest is null)
                throw new ModelPackageValidationException(validation);

            var manifest = validation.Manifest;
            var finalDirectory = Path.Combine(_modelsDirectory, "packages", manifest.PackageId.ToString("N"));
            if (Directory.Exists(finalDirectory))
                throw new InvalidOperationException($"Model package '{manifest.PackageId:D}' is already imported.");

            Directory.CreateDirectory(Path.GetDirectoryName(finalDirectory)!);
            Directory.Move(stagingDirectory, finalDirectory);

            try
            {
                var labelsPath = Path.Combine(finalDirectory, manifest.LabelsPath);
                var configuration = new ModelPackageConfiguration(
                    manifest.PackageId,
                    manifest.Purpose,
                    manifest.Name,
                    manifest.Version,
                    NormalizeRelativePath(Path.GetRelativePath(_dataDirectory, Path.Combine(finalDirectory, manifest.OnnxPath))),
                    await File.ReadAllTextAsync(labelsPath, cancellationToken).ConfigureAwait(false),
                    manifest.Sha256.ToUpperInvariant(),
                    manifest.License,
                    manifest.Source,
                    IsActive: false,
                    DateTimeOffset.UtcNow)
                {
                    ValidationStatus = manifest.ValidationStatus
                };
                await _repository.SaveModelAsync(configuration, cancellationToken).ConfigureAwait(false);
                return new ImportedModelPackage(manifest, configuration, finalDirectory);
            }
            catch
            {
                if (Directory.Exists(finalDirectory))
                    Directory.Delete(finalDirectory, recursive: true);
                throw;
            }
        }
        finally
        {
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, recursive: true);
        }
    }

    public async Task<ModelPackageConfiguration> ActivateAsync(Guid packageId, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default)
    {
        var package = await _repository.GetModelAsync(packageId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Model package '{packageId:D}' is not registered.");
        await EnsureInstalledPackageIsValidAsync(package, cancellationToken).ConfigureAwait(false);
        return await _repository.ActivateModelAsync(packageId, changedBy, changedAt, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ModelPackageConfiguration?> RollbackAsync(string purpose, string changedBy, DateTimeOffset changedAt, CancellationToken cancellationToken = default)
    {
        if (!SupportedPurposes.Contains(purpose))
            throw new ArgumentException("A supported model purpose is required.", nameof(purpose));

        var active = await _repository.GetActiveModelAsync(purpose, cancellationToken).ConfigureAwait(false);
        if (active is null)
            return null;

        var activationKey = $"model-package.{purpose}.active";
        var previousId = (await _repository.GetAuditAsync(cancellationToken).ConfigureAwait(false))
            .Where(change => string.Equals(change.ConfigurationKey, activationKey, StringComparison.Ordinal))
            .Where(change => string.Equals(change.NewValue, active.PackageId.ToString("D"), StringComparison.OrdinalIgnoreCase))
            .Select(change => Guid.TryParse(change.OldValue, out var packageId) ? packageId : (Guid?)null)
            .FirstOrDefault(packageId => packageId.HasValue);
        var previous = previousId.HasValue
            ? await _repository.GetModelAsync(previousId.Value, cancellationToken).ConfigureAwait(false)
            : null;
        if (previous is null)
            return null;
        if (!string.Equals(previous.Purpose, purpose, StringComparison.Ordinal))
            throw new InvalidDataException("The activation audit references a package with a different purpose.");

        await EnsureInstalledPackageIsValidAsync(previous, cancellationToken).ConfigureAwait(false);
        return await _repository.ActivateModelAsync(previous.PackageId, changedBy, changedAt, cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureInstalledPackageIsValidAsync(ModelPackageConfiguration package, CancellationToken cancellationToken)
    {
        var packageDirectory = Path.Combine(_modelsDirectory, "packages", package.PackageId.ToString("N"));
        var validation = await ValidateAsync(packageDirectory, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid || validation.Manifest?.PackageId != package.PackageId || !string.Equals(validation.Manifest.Purpose, package.Purpose, StringComparison.Ordinal))
            throw new ModelPackageValidationException(validation.IsValid
                ? new(validation.Manifest, [new("REGISTERED_PACKAGE_MISMATCH", "Installed manifest does not match the registered package.")], false)
                : validation);
    }

    private static async Task ValidateLabelsAsync(string labelsPath, string purpose, List<ModelPackageValidationError> errors, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(labelsPath);
            var labels = await JsonSerializer.DeserializeAsync<string[]>(stream, JsonOptions, cancellationToken).ConfigureAwait(false) ?? [];
            if (labels.Length == 0 || labels.Any(string.IsNullOrWhiteSpace))
            {
                errors.Add(new("LABELS_INVALID", "The labels file must be a non-empty JSON string array."));
                return;
            }

            if (purpose == "PersonPhoneDetector" && (!labels.Contains("person", StringComparer.OrdinalIgnoreCase) || !labels.Contains("cell phone", StringComparer.OrdinalIgnoreCase)))
                errors.Add(new("LABELS_PURPOSE_MISMATCH", "PersonPhoneDetector requires person and cell phone labels."));
            if (purpose == "HelmetDetector" && !labels.Contains("helmet", StringComparer.OrdinalIgnoreCase))
                errors.Add(new("LABELS_PURPOSE_MISMATCH", "HelmetDetector requires a helmet label."));
        }
        catch (JsonException exception)
        {
            errors.Add(new("LABELS_INVALID", exception.Message));
        }
    }

    private static void CopyDirectorySafely(string sourceRoot, string destinationRoot)
    {
        var pending = new Stack<(string Source, string Destination)>();
        pending.Push((sourceRoot, destinationRoot));
        while (pending.Count > 0)
        {
            var (source, destination) = pending.Pop();
            Directory.CreateDirectory(destination);
            foreach (var entry in Directory.EnumerateFileSystemEntries(source))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Model packages may not contain symbolic links or reparse points.");

                var target = Path.Combine(destination, Path.GetFileName(entry));
                if ((attributes & FileAttributes.Directory) != 0)
                    pending.Push((entry, target));
                else
                    File.Copy(entry, target, overwrite: false);
            }
        }
    }

    private static bool IsBelow(string root, string candidate)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var normalizedCandidate = Path.GetFullPath(candidate);
        return normalizedCandidate.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeRelativePath(string path) => path.Replace(Path.DirectorySeparatorChar, '/');

    private static ModelPackageValidationResult Invalid(ModelManifest? manifest, string code, string message) =>
        new(manifest, [new(code, message)], false);
}
