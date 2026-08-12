using System.Security.Cryptography;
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
            Directory.Delete(_root, recursive: true);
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

    [Fact]
    public async Task ImportAsync_StagesBelowDataModelsAndMovesOnlyValidatedPackageToFinalDirectory()
    {
        var package = CreatePackage();

        var imported = await _service.ImportAsync(package);

        var modelsRoot = Path.GetFullPath(Path.Combine(_root, "Data", "Models")) + Path.DirectorySeparatorChar;
        Assert.StartsWith(modelsRoot, Path.GetFullPath(imported.PackageDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain($"{Path.DirectorySeparatorChar}.staging{Path.DirectorySeparatorChar}", imported.PackageDirectory, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(imported.PackageDirectory, "manifest.json")));
        Assert.All(_inspector.InspectedPaths, inspected =>
            Assert.Contains($"{Path.DirectorySeparatorChar}.staging{Path.DirectorySeparatorChar}", inspected, StringComparison.OrdinalIgnoreCase));
        var persisted = await new ConfigurationRepository(_database.Database).GetModelAsync(imported.Configuration.PackageId);
        Assert.Equal("BaselineOnly", persisted!.ValidationStatus);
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
