using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.Json;
using YoloSafe.Infrastructure.Inference;
using YoloSafe.Infrastructure.Paths;
using YoloSafe.Infrastructure.Persistence;
using YoloSafe.Infrastructure.Tests.Persistence;
using Xunit;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class ModelPackageServiceTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "YoloSafeModelTests", Guid.NewGuid().ToString("N"));
    private PersistenceTestDatabase _database = null!;
    private RecordingOnnxInspector _inspector = null!;
    private ModelPackageService _service = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        _database = await PersistenceTestDatabase.CreateAsync();
        _inspector = new RecordingOnnxInspector();
        var appPaths = new AppPaths(Path.Combine(_root, "Data", "yolo-safe.db"));
        _service = new ModelPackageService(appPaths, new ConfigurationRepository(_database.Database), _inspector);
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        if (Directory.Exists(_root))
            DeleteTreeWithoutFollowingReparsePoints(_root);
    }

    [Theory]
    [InlineData("../outside.onnx")]
    [InlineData("C:\\outside.onnx")]
    [InlineData("\\\\server\\share\\outside.onnx")]
    public async Task ValidateAsync_RejectsModelPathOutsidePackage(string path)
    {
        var package = CreatePackage(manifest => manifest with { OnnxPath = path });

        var result = await _service.ValidateAsync(package);

        Assert.Contains(result.Errors, error => error.Code == "MODEL_PATH_OUTSIDE_PACKAGE");
    }

    [Fact]
    public async Task ValidateAsync_RejectsEmptyOrMismatchedHash()
    {
        var emptyHash = CreatePackage(manifest => manifest with { Sha256 = "" });
        var wrongHash = CreatePackage(manifest => manifest with { Sha256 = new string('0', 64) });

        var emptyResult = await _service.ValidateAsync(emptyHash);
        var mismatchResult = await _service.ValidateAsync(wrongHash);

        Assert.Contains(emptyResult.Errors, error => error.Code == "MODEL_HASH_REQUIRED");
        Assert.Contains(mismatchResult.Errors, error => error.Code == "MODEL_HASH_MISMATCH");
    }

    [Fact]
    public async Task ValidateAsync_RejectsMissingLicenseFileOrMetadata()
    {
        var missingFile = CreatePackage();
        File.Delete(Path.Combine(missingFile, "LICENSE.txt"));
        var missingMetadata = CreatePackage(manifest => manifest with { License = "" });

        var fileResult = await _service.ValidateAsync(missingFile);
        var metadataResult = await _service.ValidateAsync(missingMetadata);

        Assert.Contains(fileResult.Errors, error => error.Code == "LICENSE_FILE_MISSING");
        Assert.Contains(metadataResult.Errors, error => error.Code == "LICENSE_METADATA_REQUIRED");
    }

    [Theory]
    [InlineData("CustomDecoder", "YoloX.Raw")]
    [InlineData("YoloX", "Unknown.Tensor")]
    public async Task ValidateAsync_RejectsUnknownDecoderOrOutputContract(string decoder, string outputContract)
    {
        var package = CreatePackage(manifest => manifest with { Decoder = decoder, OutputContract = outputContract });

        var result = await _service.ValidateAsync(package);

        Assert.Contains(result.Errors, error => error.Code is "UNKNOWN_DECODER" or "UNKNOWN_OUTPUT_CONTRACT");
    }

    [Theory]
    [InlineData("")]
    [InlineData("PersonPhoneDetector,HelmetDetector")]
    [InlineData("UnreviewedPurpose")]
    public async Task ValidateAsync_RejectsMissingMultipleOrUnknownPurpose(string purpose)
    {
        var package = CreatePackage(manifest => manifest with { Purpose = purpose });

        var result = await _service.ValidateAsync(package);

        Assert.Contains(result.Errors, error => error.Code == "INVALID_MODEL_PURPOSE");
    }

    [Theory]
    [InlineData("BaselineOnly", false)]
    [InlineData("ProductionValidated", true)]
    public async Task ValidateAsync_ReportsExplicitValidationState(string status, bool productionReady)
    {
        var package = CreatePackage(manifest => manifest with { ValidationStatus = status });

        var result = await _service.ValidateAsync(package);

        Assert.True(result.IsValid);
        Assert.Equal(productionReady, result.IsProductionReady);
    }

    [Fact]
    public async Task ValidateAsync_RejectsManifestContractThatDoesNotMatchInspectedOnnxMetadata()
    {
        _inspector.Metadata = _inspector.Metadata with { OutputContract = "Other.Contract" };
        var package = CreatePackage();

        var result = await _service.ValidateAsync(package);

        Assert.Contains(result.Errors, error => error.Code == "ONNX_OUTPUT_CONTRACT_MISMATCH");
    }

    [Theory]
    [InlineData("root")]
    [InlineData("onnx")]
    [InlineData("labels")]
    [InlineData("license")]
    public async Task ValidateAsync_RejectsJunctionAtPackageRootOrAnyManifestPathComponent(string target)
    {
        var package = CreatePackage();
        string pathToValidate;
        if (target == "root")
        {
            pathToValidate = Path.Combine(_root, "package-root-junction");
            CreateJunction(pathToValidate, package);
        }
        else
        {
            var outside = Path.Combine(_root, "outside", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outside);
            var fileName = target switch
            {
                "onnx" => "model.onnx",
                "labels" => "labels.json",
                _ => "LICENSE.txt"
            };
            File.Copy(Path.Combine(package, fileName), Path.Combine(outside, fileName));
            var junction = Path.Combine(package, target + "-junction");
            CreateJunction(junction, outside);
            RewriteManifest(package, manifest => target switch
            {
                "onnx" => manifest with { OnnxPath = $"{target}-junction/{fileName}" },
                "labels" => manifest with { LabelsPath = $"{target}-junction/{fileName}" },
                _ => manifest with { LicensePath = $"{target}-junction/{fileName}" }
            });
            pathToValidate = package;
        }

        var result = await _service.ValidateAsync(pathToValidate);

        Assert.Contains(result.Errors, error => error.Code == "PACKAGE_REPARSE_POINT");
    }

    [Fact]
    public async Task ImportAsync_RejectsDirectorySwappedToJunctionBetweenEnumerationAndOpen()
    {
        var package = CreatePackage();
        var modelDirectory = Path.Combine(package, "model-dir");
        Directory.CreateDirectory(modelDirectory);
        File.Move(Path.Combine(package, "model.onnx"), Path.Combine(modelDirectory, "model.onnx"));
        RewriteManifest(package, manifest => manifest with { OnnxPath = "model-dir/model.onnx" });
        var outside = Path.Combine(_root, "race-outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "model.onnx"), "swapped malicious model");
        var observer = new SwapDirectoryObserver(modelDirectory, outside);
        _service = new ModelPackageService(new AppPaths(Path.Combine(_root, "Data", "yolo-safe.db")), new ConfigurationRepository(_database.Database), _inspector, observer);

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => _service.ImportAsync(package));

        Assert.Contains("reparse", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImportAsync_StagesBelowDataModelsAndMovesOnlyValidatedPackageToFinalDirectory()
    {
        var package = CreatePackage();

        var imported = await _service.ImportAsync(package);

        var modelsRoot = Path.GetFullPath(Path.Combine(_root, "Data", "Models")) + Path.DirectorySeparatorChar;
        Assert.StartsWith(modelsRoot, Path.GetFullPath(imported.PackageDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain($"{Path.DirectorySeparatorChar}.staging{Path.DirectorySeparatorChar}", imported.PackageDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(imported.PackageDirectory, "manifest.json")));
        Assert.Contains(_inspector.InspectedPaths, inspected =>
            inspected.Contains($"{Path.DirectorySeparatorChar}.staging{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(_inspector.InspectedPaths, inspected =>
            inspected.Contains($"{Path.DirectorySeparatorChar}packages{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
        var persisted = await new ConfigurationRepository(_database.Database).GetModelAsync(imported.Configuration.PackageId);
        Assert.Equal("BaselineOnly", persisted!.ValidationStatus);
        Assert.Equal("Ready", persisted.ImportState);
        Assert.Contains("YoloX.Raw", persisted.ManifestJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActivateAndRollback_KeepExactlyOneActivePackageAndPreservePreviousPackage()
    {
        var first = await _service.ImportAsync(CreatePackage(manifest => manifest with { PackageId = Guid.NewGuid(), Version = "1.0.0" }));
        var second = await _service.ImportAsync(CreatePackage(manifest => manifest with { PackageId = Guid.NewGuid(), Version = "2.0.0" }));

        await _service.ActivateAsync(first.Configuration.PackageId, "operator-1", DateTimeOffset.UnixEpoch.AddMinutes(1));
        await _service.ActivateAsync(second.Configuration.PackageId, "operator-1", DateTimeOffset.UnixEpoch.AddMinutes(2));

        var repository = new ConfigurationRepository(_database.Database);
        Assert.Equal(second.Configuration.PackageId, (await repository.GetActiveModelAsync("PersonPhoneDetector"))!.PackageId);
        Assert.Equal(2, (await repository.GetModelsAsync("PersonPhoneDetector", activeOnly: false)).Count);

        var rolledBack = await _service.RollbackAsync("PersonPhoneDetector", "operator-2", DateTimeOffset.UnixEpoch.AddMinutes(3));

        Assert.NotNull(rolledBack);
        Assert.Equal(first.Configuration.PackageId, rolledBack.PackageId);
        Assert.Equal(first.Configuration.PackageId, (await repository.GetActiveModelAsync("PersonPhoneDetector"))!.PackageId);
        Assert.Single(await repository.GetModelsAsync("PersonPhoneDetector", activeOnly: true));
    }

    [Fact]
    public async Task RollbackAsync_IgnoresNewerPackageThatWasImportedButNeverActivated()
    {
        var first = await _service.ImportAsync(CreatePackage(manifest => manifest with { PackageId = Guid.NewGuid(), Version = "1.0.0" }));
        var second = await _service.ImportAsync(CreatePackage(manifest => manifest with { PackageId = Guid.NewGuid(), Version = "2.0.0" }));
        var neverActivated = await _service.ImportAsync(CreatePackage(manifest => manifest with { PackageId = Guid.NewGuid(), Version = "3.0.0" }));
        await _service.ActivateAsync(first.Configuration.PackageId, "operator-1", DateTimeOffset.UnixEpoch.AddMinutes(1));
        await _service.ActivateAsync(second.Configuration.PackageId, "operator-1", DateTimeOffset.UnixEpoch.AddMinutes(2));

        var rolledBack = await _service.RollbackAsync("PersonPhoneDetector", "operator-2", DateTimeOffset.UnixEpoch.AddMinutes(3));

        Assert.Equal(first.Configuration.PackageId, rolledBack!.PackageId);
        Assert.NotEqual(neverActivated.Configuration.PackageId, rolledBack.PackageId);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("license")]
    [InlineData("source")]
    [InlineData("status")]
    [InlineData("decoder")]
    [InlineData("input")]
    [InlineData("labels")]
    public async Task ActivateAsync_RejectsAnyDriftFromPersistedSecurityIdentity(string field)
    {
        var imported = await _service.ImportAsync(CreatePackage());
        var manifestPath = Path.Combine(imported.PackageDirectory, "manifest.json");
        var manifest = JsonSerializer.Deserialize<ModelManifest>(await File.ReadAllTextAsync(manifestPath))!;
        manifest = field switch
        {
            "version" => manifest with { Version = "9.9.9" },
            "license" => manifest with { License = "Different reviewed license" },
            "source" => manifest with { Source = "https://example.invalid/different-source" },
            "status" => manifest with { ValidationStatus = "ProductionValidated" },
            "decoder" => manifest with { Decoder = "YoloX", OutputContract = "YoloX.Raw", ThirdPartyNotices = "changed contract binding" },
            "input" => manifest with { InputName = "different-input" },
            _ => manifest
        };
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest));
        if (field == "labels")
            await File.WriteAllTextAsync(Path.Combine(imported.PackageDirectory, "labels.json"), "[\"person\",\"cell phone\",\"truck\"]");

        await Assert.ThrowsAsync<ModelPackageValidationException>(() =>
            _service.ActivateAsync(imported.Configuration.PackageId, "operator", DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task ReconcileImportsAsync_CompletesPendingPackageAfterReadyUpdateFailure()
    {
        await using var failure = await ReadyUpdateFailure.CreateAsync(_database.Database);
        var package = CreatePackage();

        await Assert.ThrowsAnyAsync<Exception>(() => _service.ImportAsync(package));
        var pending = Assert.Single(await new ConfigurationRepository(_database.Database).GetModelsByImportStateAsync("Pending"));
        Assert.True(Directory.Exists(Path.Combine(_root, "Data", "Models", "packages", pending.PackageId.ToString("N"))));
        await failure.DisposeAsync();

        var errors = await _service.ReconcileImportsAsync();

        Assert.Empty(errors);
        Assert.Equal("Ready", (await new ConfigurationRepository(_database.Database).GetModelAsync(pending.PackageId))!.ImportState);
    }

    [Fact]
    public async Task ImportAsync_CancellationAfterPublicationLeavesPendingPackageForRestartReconciliation()
    {
        using var cancellation = new CancellationTokenSource();
        var observer = new CancelBeforeCompleteObserver(cancellation);
        _service = new ModelPackageService(new AppPaths(Path.Combine(_root, "Data", "yolo-safe.db")), new ConfigurationRepository(_database.Database), _inspector, observer);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _service.ImportAsync(CreatePackage(), cancellation.Token));
        var pending = Assert.Single(await new ConfigurationRepository(_database.Database).GetModelsByImportStateAsync("Pending"));
        Assert.True(Directory.Exists(Path.Combine(_root, "Data", "Models", "packages", pending.PackageId.ToString("N"))));

        var restarted = new ModelPackageService(new AppPaths(Path.Combine(_root, "Data", "yolo-safe.db")), new ConfigurationRepository(_database.Database), _inspector);
        Assert.Empty(await restarted.ReconcileImportsAsync());
        Assert.Equal("Ready", (await new ConfigurationRepository(_database.Database).GetModelAsync(pending.PackageId))!.ImportState);
    }

    [Fact]
    public async Task ImportAsync_StagingCleanupFailureDoesNotMaskOriginalPublicationFailure()
    {
        using var observer = new FailPublicationAndLockCleanupObserver();
        _service = new ModelPackageService(new AppPaths(Path.Combine(_root, "Data", "yolo-safe.db")), new ConfigurationRepository(_database.Database), _inspector, observer);

        var exception = await Assert.ThrowsAsync<TestPublicationException>(() => _service.ImportAsync(CreatePackage()));

        Assert.Equal("original publication failure", exception.Message);
        Assert.True(observer.CleanupWasAttempted);
    }

    private string CreatePackage(Func<ModelManifest, ModelManifest>? mutate = null)
    {
        var directory = Path.Combine(_root, "source", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var modelBytes = "not-a-real-onnx-model"u8.ToArray();
        File.WriteAllBytes(Path.Combine(directory, "model.onnx"), modelBytes);
        File.WriteAllText(Path.Combine(directory, "labels.json"), "[\"person\",\"cell phone\"]");
        File.WriteAllText(Path.Combine(directory, "LICENSE.txt"), "Reviewed test license");
        var manifest = new ModelManifest(
            Guid.NewGuid(),
            "PersonPhoneDetector",
            "Test detector",
            "1.0.0",
            "model.onnx",
            "labels.json",
            "LICENSE.txt",
            Convert.ToHexString(SHA256.HashData(modelBytes)),
            "Apache-2.0",
            "https://example.invalid/reviewed-source",
            "YoloX",
            "YoloX.Raw",
            "images",
            [1, 3, 640, 640],
            "output",
            [-1, -1, 85],
            "BaselineOnly",
            "Synthetic test package only.",
            "No third-party binary included.");
        manifest = mutate?.Invoke(manifest) ?? manifest;
        File.WriteAllText(Path.Combine(directory, "manifest.json"), JsonSerializer.Serialize(manifest));
        return directory;
    }

    private static void RewriteManifest(string package, Func<ModelManifest, ModelManifest> mutate)
    {
        var path = Path.Combine(package, "manifest.json");
        var manifest = JsonSerializer.Deserialize<ModelManifest>(File.ReadAllText(path))!;
        File.WriteAllText(path, JsonSerializer.Serialize(mutate(manifest)));
    }

    private static void CreateJunction(string junction, string target)
    {
        var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "/c", "mklink", "/J", junction, target }
        }) ?? throw new InvalidOperationException("cmd.exe could not start.");
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private static void DeleteTreeWithoutFollowingReparsePoints(string root)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(root))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                if ((attributes & FileAttributes.Directory) != 0)
                    Directory.Delete(entry);
                else
                    File.Delete(entry);
            }
            else if ((attributes & FileAttributes.Directory) != 0)
            {
                DeleteTreeWithoutFollowingReparsePoints(entry);
            }
            else
            {
                File.Delete(entry);
            }
        }
        Directory.Delete(root);
    }

    private sealed class SwapDirectoryObserver(string directory, string outside) : IModelPackageFileSystemObserver
    {
        private int _swapped;

        public void BeforeOpeningSourceEntry(string path)
        {
            if (!string.Equals(path, directory, StringComparison.OrdinalIgnoreCase) || Interlocked.Exchange(ref _swapped, 1) != 0)
                return;
            Directory.Delete(directory, recursive: true);
            CreateJunction(directory, outside);
        }

        public void BeforeCompletingImport(Guid packageId, string finalDirectory) { }

        public void BeforeCleaningStaging(string stagingDirectory) { }
    }

    private sealed class CancelBeforeCompleteObserver(CancellationTokenSource cancellation) : IModelPackageFileSystemObserver
    {
        public void BeforeOpeningSourceEntry(string path) { }
        public void BeforeCompletingImport(Guid packageId, string finalDirectory) => cancellation.Cancel();
        public void BeforeCleaningStaging(string stagingDirectory) { }
    }

    private sealed class FailPublicationAndLockCleanupObserver : IModelPackageFileSystemObserver, IDisposable
    {
        private FileStream? _lock;
        public bool CleanupWasAttempted { get; private set; }
        public void BeforeOpeningSourceEntry(string path) { }
        public void BeforeCompletingImport(Guid packageId, string finalDirectory) => throw new TestPublicationException("original publication failure");
        public void BeforeCleaningStaging(string stagingDirectory)
        {
            CleanupWasAttempted = true;
            _lock = new FileStream(Path.Combine(stagingDirectory, "manifest.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        public void Dispose() => _lock?.Dispose();
    }

    private sealed class TestPublicationException(string message) : Exception(message);

    private sealed class ReadyUpdateFailure : IAsyncDisposable
    {
        private readonly SqliteDatabase _database;
        private bool _disposed;

        private ReadyUpdateFailure(SqliteDatabase database) => _database = database;

        public static async Task<ReadyUpdateFailure> CreateAsync(SqliteDatabase database)
        {
            await using var connection = await database.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER FailReadyUpdate BEFORE UPDATE OF ImportState ON ModelPackages WHEN NEW.ImportState = 'Ready' BEGIN SELECT RAISE(FAIL, 'ready update failed'); END;";
            await command.ExecuteNonQueryAsync();
            return new(database);
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
                return;
            _disposed = true;
            await using var connection = await _database.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TRIGGER IF EXISTS FailReadyUpdate;";
            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed class RecordingOnnxInspector : IOnnxModelInspector
    {
        public OnnxModelMetadata Metadata { get; set; } = new("images", [1, 3, 640, 640], "output", [-1, -1, 85], "YoloX.Raw");

        public List<string> InspectedPaths { get; } = [];

        public Task<OnnxModelMetadata> InspectAsync(string onnxPath, CancellationToken cancellationToken = default)
        {
            InspectedPaths.Add(onnxPath);
            return Task.FromResult(Metadata);
        }
    }
}
