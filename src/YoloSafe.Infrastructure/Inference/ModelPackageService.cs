using System.Security.Cryptography;
using System.Text.Json;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Infrastructure.Paths;

namespace YoloSafe.Infrastructure.Inference;

/// <summary>Validates, imports, reconciles, activates, and rolls back reviewed offline model packages.</summary>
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
    private readonly IModelPackageFileSystemObserver? _observer;

    public ModelPackageService(
        AppPaths appPaths,
        IConfigurationRepository repository,
        IOnnxModelInspector inspector,
        IModelPackageFileSystemObserver? observer = null)
    {
        ArgumentNullException.ThrowIfNull(appPaths);
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        _observer = observer;
        _dataDirectory = Path.GetFullPath(appPaths.DataDirectory);
        _modelsDirectory = Path.Combine(_dataDirectory, "Models");
    }

    public async Task<ModelPackageValidationResult> ValidateAsync(string packageDirectory, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(packageDirectory) || !Directory.Exists(packageDirectory))
            return Invalid(null, "PACKAGE_DIRECTORY_MISSING", "The model package directory does not exist.");

        try
        {
            using var package = WindowsLockedModelPackage.Open(packageDirectory);
            return await ValidateLockedAsync(package, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException exception) when (exception.Message.Contains("reparse", StringComparison.OrdinalIgnoreCase))
        {
            return Invalid(null, "PACKAGE_REPARSE_POINT", exception.Message);
        }
        catch (IOException exception)
        {
            return Invalid(null, "PACKAGE_ACCESS_FAILED", exception.Message);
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

        Exception? originalFailure = null;
        try
        {
            WindowsLockedModelPackage.CreateSnapshot(Path.GetFullPath(sourcePackageDirectory), stagingDirectory, _observer);
            using var stagedPackage = WindowsLockedModelPackage.Open(stagingDirectory);
            var validation = await ValidateLockedAsync(stagedPackage, cancellationToken).ConfigureAwait(false);
            if (!validation.IsValid || validation.Manifest is null)
                throw new ModelPackageValidationException(validation);

            var manifest = validation.Manifest;
            if (await _repository.GetModelAsync(manifest.PackageId, cancellationToken).ConfigureAwait(false) is not null)
                throw new InvalidOperationException($"Model package '{manifest.PackageId:D}' is already registered.");

            var finalDirectory = GetFinalDirectory(manifest.PackageId);
            if (Directory.Exists(finalDirectory))
                throw new InvalidOperationException($"Model package directory '{manifest.PackageId:D}' already exists and requires reconciliation.");

            var labelsJson = await stagedPackage.ReadAllTextAsync(manifest.LabelsPath, cancellationToken).ConfigureAwait(false);
            var manifestJson = SerializeManifest(manifest);
            var pending = new ModelPackageConfiguration(
                manifest.PackageId,
                manifest.Purpose,
                manifest.Name,
                manifest.Version,
                NormalizeRelativePath(Path.GetRelativePath(_dataDirectory, Path.Combine(finalDirectory, manifest.OnnxPath))),
                labelsJson,
                manifest.Sha256.ToUpperInvariant(),
                manifest.License,
                manifest.Source,
                IsActive: false,
                DateTimeOffset.UtcNow)
            {
                ValidationStatus = manifest.ValidationStatus,
                ManifestJson = manifestJson,
                ImportState = "Pending"
            };

            await _repository.SaveModelAsync(pending, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            stagedPackage.CopyTo(finalDirectory);

            using (var publishedPackage = WindowsLockedModelPackage.Open(finalDirectory))
            {
                var publishedValidation = await ValidateLockedAsync(publishedPackage, cancellationToken).ConfigureAwait(false);
                ThrowIfIdentityMismatch(pending, publishedValidation, publishedPackage);
                _observer?.BeforeCompletingImport(manifest.PackageId, finalDirectory);
                cancellationToken.ThrowIfCancellationRequested();
                await _repository.SetModelImportStateAsync(manifest.PackageId, "Pending", "Ready", cancellationToken).ConfigureAwait(false);
            }

            return new ImportedModelPackage(manifest, pending with { ImportState = "Ready" }, finalDirectory);
        }
        catch (Exception exception)
        {
            originalFailure = exception;
            throw;
        }
        finally
        {
            try
            {
                _observer?.BeforeCleaningStaging(stagingDirectory);
                if (Directory.Exists(stagingDirectory))
                    Directory.Delete(stagingDirectory, recursive: true);
            }
            catch when (originalFailure is not null)
            {
                // Never replace the security/database/cancellation failure with best-effort staging cleanup.
            }
        }
    }

    public async Task<IReadOnlyList<ModelPackageValidationError>> ReconcileImportsAsync(CancellationToken cancellationToken = default)
    {
        var errors = new List<ModelPackageValidationError>();
        var pending = await _repository.GetModelsByImportStateAsync("Pending", cancellationToken).ConfigureAwait(false);
        foreach (var package in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var finalDirectory = GetFinalDirectory(package.PackageId);
            if (!Directory.Exists(finalDirectory))
            {
                await _repository.DeleteModelRegistrationAsync(package.PackageId, cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                using var published = WindowsLockedModelPackage.Open(finalDirectory);
                var validation = await ValidateLockedAsync(published, cancellationToken).ConfigureAwait(false);
                ThrowIfIdentityMismatch(package, validation, published);
                await _repository.SetModelImportStateAsync(package.PackageId, "Pending", "Ready", cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                errors.Add(new("PENDING_IMPORT_RECONCILIATION_FAILED", $"{package.PackageId:D}: {exception.Message}"));
                if (TryDeleteDirectory(finalDirectory))
                    await _repository.DeleteModelRegistrationAsync(package.PackageId, cancellationToken).ConfigureAwait(false);
            }
        }
        return errors.AsReadOnly();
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

        var current = await _repository.GetActiveModelAsync(purpose, cancellationToken).ConfigureAwait(false);
        if (current is null)
            return null;

        return await _repository.RollbackModelAsync(
            purpose,
            current.PackageId,
            EnsureInstalledPackageIsValidAsync,
            changedBy,
            changedAt,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureInstalledPackageIsValidAsync(ModelPackageConfiguration package, CancellationToken cancellationToken)
    {
        if (!string.Equals(package.ImportState, "Ready", StringComparison.Ordinal))
            throw new ModelPackageValidationException(Invalid(null, "PACKAGE_IMPORT_NOT_READY", "The package import has not completed."));
        var packageDirectory = GetFinalDirectory(package.PackageId);
        try
        {
            using var locked = WindowsLockedModelPackage.Open(packageDirectory);
            var validation = await ValidateLockedAsync(locked, cancellationToken).ConfigureAwait(false);
            ThrowIfIdentityMismatch(package, validation, locked);
        }
        catch (InvalidDataException exception) when (exception.Message.Contains("reparse", StringComparison.OrdinalIgnoreCase))
        {
            throw new ModelPackageValidationException(Invalid(null, "PACKAGE_REPARSE_POINT", exception.Message));
        }
    }

    private async Task<ModelPackageValidationResult> ValidateLockedAsync(WindowsLockedModelPackage package, CancellationToken cancellationToken)
    {
        ModelManifest? manifest;
        try
        {
            var manifestJson = await package.ReadAllTextAsync("manifest.json", cancellationToken).ConfigureAwait(false);
            manifest = JsonSerializer.Deserialize<ModelManifest>(manifestJson, JsonOptions);
        }
        catch (FileNotFoundException)
        {
            return Invalid(null, "MANIFEST_MISSING", "manifest.json is required.");
        }
        catch (JsonException exception)
        {
            return Invalid(null, "MANIFEST_INVALID", exception.Message);
        }

        if (manifest is null)
            return Invalid(null, "MANIFEST_INVALID", "manifest.json did not contain a manifest.");

        var errors = new List<ModelPackageValidationError>();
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

        var onnx = OpenRequired(manifest.OnnxPath, "MODEL_PATH_OUTSIDE_PACKAGE", "MODEL_FILE_MISSING");
        var labels = OpenRequired(manifest.LabelsPath, "LABELS_PATH_OUTSIDE_PACKAGE", "LABELS_FILE_MISSING");
        var license = OpenRequired(manifest.LicensePath, "LICENSE_PATH_OUTSIDE_PACKAGE", "LICENSE_FILE_MISSING");

        if (onnx is not null && !string.IsNullOrWhiteSpace(manifest.Sha256) && manifest.Sha256.Length == 64 && manifest.Sha256.All(Uri.IsHexDigit))
        {
            using (onnx)
            {
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(onnx, cancellationToken).ConfigureAwait(false));
                if (!string.Equals(actualHash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                    Add("MODEL_HASH_MISMATCH", "The ONNX file does not match the manifest SHA-256.");
            }
        }

        if (labels is not null)
        {
            using (labels)
                await ValidateLabelsAsync(labels, manifest.Purpose, errors, cancellationToken).ConfigureAwait(false);
        }
        if (license is not null)
        {
            using (license)
            using (var reader = new StreamReader(license))
            {
                if (string.IsNullOrWhiteSpace(await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false)))
                    Add("LICENSE_FILE_EMPTY", "The package license file must contain readable license text.");
            }
        }

        if (onnx is not null && expectedContract is not null && string.Equals(expectedContract, manifest.OutputContract, StringComparison.Ordinal))
        {
            try
            {
                var metadata = await _inspector.InspectAsync(package.GetFullPath(manifest.OnnxPath), cancellationToken).ConfigureAwait(false);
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

        return new(manifest, errors.AsReadOnly(), errors.Count == 0 && string.Equals(manifest.ValidationStatus, "ProductionValidated", StringComparison.Ordinal));

        void Add(string code, string message) => errors.Add(new(code, message));

        Stream? OpenRequired(string? relativePath, string outsideCode, string missingCode)
        {
            try
            {
                return package.OpenRead(relativePath ?? string.Empty);
            }
            catch (InvalidDataException exception)
            {
                Add(outsideCode, exception.Message);
                return null;
            }
            catch (FileNotFoundException exception)
            {
                Add(missingCode, exception.Message);
                return null;
            }
        }
    }

    private void ThrowIfIdentityMismatch(ModelPackageConfiguration persisted, ModelPackageValidationResult validation, WindowsLockedModelPackage package)
    {
        if (!validation.IsValid || validation.Manifest is null)
            throw new ModelPackageValidationException(validation);
        var manifest = validation.Manifest;
        var labels = package.ReadAllTextAsync(manifest.LabelsPath, CancellationToken.None).GetAwaiter().GetResult();
        var onnxRelativePath = NormalizeRelativePath(Path.GetRelativePath(_dataDirectory, Path.Combine(package.Root, manifest.OnnxPath)));
        var matches = manifest.PackageId == persisted.PackageId
            && string.Equals(manifest.Purpose, persisted.Purpose, StringComparison.Ordinal)
            && string.Equals(manifest.Name, persisted.Name, StringComparison.Ordinal)
            && string.Equals(manifest.Version, persisted.Version, StringComparison.Ordinal)
            && string.Equals(onnxRelativePath, persisted.OnnxRelativePath, StringComparison.Ordinal)
            && string.Equals(labels, persisted.LabelsJson, StringComparison.Ordinal)
            && string.Equals(manifest.Sha256, persisted.Sha256, StringComparison.OrdinalIgnoreCase)
            && string.Equals(manifest.License, persisted.License, StringComparison.Ordinal)
            && string.Equals(manifest.Source, persisted.Source, StringComparison.Ordinal)
            && string.Equals(manifest.ValidationStatus, persisted.ValidationStatus, StringComparison.Ordinal)
            && string.Equals(SerializeManifest(manifest), persisted.ManifestJson, StringComparison.Ordinal);
        if (!matches)
            throw new ModelPackageValidationException(Invalid(manifest, "REGISTERED_PACKAGE_MISMATCH", "Installed package identity differs from its persisted approved identity."));
    }

    private static async Task ValidateLabelsAsync(Stream labelsStream, string purpose, List<ModelPackageValidationError> errors, CancellationToken cancellationToken)
    {
        try
        {
            var labels = await JsonSerializer.DeserializeAsync<string[]>(labelsStream, JsonOptions, cancellationToken).ConfigureAwait(false) ?? [];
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

    private string GetFinalDirectory(Guid packageId) => Path.Combine(_modelsDirectory, "packages", packageId.ToString("N"));

    private static string SerializeManifest(ModelManifest manifest) => JsonSerializer.Serialize(manifest, JsonOptions);

    private static bool TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string NormalizeRelativePath(string path) => path.Replace(Path.DirectorySeparatorChar, '/');

    private static ModelPackageValidationResult Invalid(ModelManifest? manifest, string code, string message) => new(manifest, [new(code, message)], false);
}
