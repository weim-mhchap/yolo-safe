using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using YoloSafe.Infrastructure.Inference;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class FixedModelLoaderTests
{
    [Fact]
    public async Task LoadAsync_MissingFixedDirectory_ReturnsDisplayableValidationError()
    {
        using var fixture = new InferenceTestModel();

        var result = await new FixedModelLoader().LoadAsync(fixture.Root, "PersonPhone");

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal("MODEL_DIRECTORY_MISSING", error.Code);
        Assert.Contains("PersonPhone", error.Message);
    }

    [Fact]
    public async Task LoadAsync_MissingRequiredFile_ReportsItsFileName()
    {
        using var fixture = new InferenceTestModel();
        var package = fixture.CreatePackage();
        File.Delete(Path.Combine(package, "labels.txt"));

        var result = await new FixedModelLoader().LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error => error.Code == "FILE_MISSING" && error.Message.Contains("labels.txt"));
    }

    [Fact]
    public async Task LoadAsync_ManifestPathEscapesConfiguredRoot_RejectsBeforeInspection()
    {
        using var fixture = new InferenceTestModel();
        fixture.CreatePackage(configure: manifest => manifest.ModelFile = "../../outside.onnx");

        var inspector = new RecordingInspector();
        var result = await new FixedModelLoader(inspector).LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error => error.Code == "PATH_OUTSIDE_MODEL_ROOT");
        Assert.False(inspector.WasCalled);
    }

    [Fact]
    public async Task LoadAsync_ManifestReferencesAnotherPurposePackage_RejectsBeforeInspection()
    {
        using var fixture = new InferenceTestModel();
        fixture.CreatePackage("SafetyHelmet");
        fixture.CreatePackage(configure: manifest =>
        {
            manifest.ModelFile = "../SafetyHelmet/model.onnx";
            manifest.LabelsFile = "../SafetyHelmet/labels.txt";
            manifest.LicenseFile = "../SafetyHelmet/LICENSE.txt";
        });

        var inspector = new RecordingInspector();
        var result = await new FixedModelLoader(inspector).LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error => error.Code == "PATH_OUTSIDE_PACKAGE_DIRECTORY");
        Assert.False(inspector.WasCalled);
    }

    [Fact]
    public async Task LoadAsync_ModelHashDiffersFromManifest_ReturnsShaMismatch()
    {
        using var fixture = new InferenceTestModel();
        fixture.CreatePackage(configure: manifest => manifest.Sha256 = new string('0', 64));

        var result = await new FixedModelLoader(new RecordingInspector()).LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error => error.Code == "SHA256_MISMATCH");
    }

    [Fact]
    public async Task LoadAsync_LabelsContainOnlyWhitespace_ReturnsLabelsEmpty()
    {
        using var fixture = new InferenceTestModel();
        var package = fixture.CreatePackage();
        File.WriteAllText(Path.Combine(package, "labels.txt"), "  \r\n\t");

        var result = await new FixedModelLoader(new RecordingInspector()).LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error => error.Code == "LABELS_EMPTY");
    }

    [Fact]
    public async Task LoadAsync_LicenseContainsOnlyWhitespace_ReturnsLicenseEmpty()
    {
        using var fixture = new InferenceTestModel();
        var package = fixture.CreatePackage();
        File.WriteAllText(Path.Combine(package, "LICENSE.txt"), "  \r\n\t");

        var result = await new FixedModelLoader(new RecordingInspector()).LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error => error.Code == "LICENSE_EMPTY");
    }

    [Fact]
    public async Task LoadAsync_UnknownDecoder_ReturnsDecoderUnsupported()
    {
        using var fixture = new InferenceTestModel();
        fixture.CreatePackage(configure: manifest => manifest.Decoder = "mystery");

        var result = await new FixedModelLoader(new RecordingInspector()).LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error => error.Code == "DECODER_UNSUPPORTED");
    }

    [Fact]
    public async Task LoadAsync_Yolo26EndToEndContract_AcceptsSixColumnOutput()
    {
        using var fixture = new InferenceTestModel();
        fixture.CreatePackage(configure: manifest =>
        {
            manifest.Decoder = "YOLO26";
            manifest.OutputDimensions = [1, 300, 6];
        });
        var metadata = new OnnxModelMetadata(
            new OnnxTensorMetadata("input", TensorElementType.Float, [1, 3, 2, 2]),
            new OnnxTensorMetadata("output", TensorElementType.Float, [1, 300, 6]));

        var result = await new FixedModelLoader(new RecordingInspector(metadata)).LoadAsync(fixture.Root, "PersonPhone");

        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task LoadAsync_RequiredManifestFieldIsBlank_ReturnsFieldError()
    {
        using var fixture = new InferenceTestModel();
        fixture.CreatePackage(configure: manifest => manifest.Name = " ");

        var result = await new FixedModelLoader(new RecordingInspector()).LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error =>
            error.Code == "MANIFEST_FIELD_MISSING" && error.Message.Contains("name", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LoadAsync_MetadataDimensionsDifferFromManifest_ReturnsContractMismatch()
    {
        using var fixture = new InferenceTestModel();
        fixture.CreatePackage();
        var metadata = new OnnxModelMetadata(
            new OnnxTensorMetadata("input", TensorElementType.Float, [1, 3, 640, 640]),
            new OnnxTensorMetadata("output", TensorElementType.Float, [1, 8400, 7]));

        var result = await new FixedModelLoader(new RecordingInspector(metadata)).LoadAsync(fixture.Root, "PersonPhone");

        Assert.Contains(result.Errors, error => error.Code == "ONNX_INPUT_CONTRACT_MISMATCH");
        Assert.Contains(result.Errors, error => error.Code == "ONNX_OUTPUT_CONTRACT_MISMATCH");
    }

    [Fact]
    public async Task LoadAsync_ValidReviewedPackage_ReturnsReadOnlyDescriptor()
    {
        using var fixture = new InferenceTestModel();
        fixture.CreatePackage(configure: manifest => manifest.OutputDimensions = [1, 4, 7]);
        var metadata = new OnnxModelMetadata(
            new OnnxTensorMetadata("input", TensorElementType.Float, [1, 3, 2, 2]),
            new OnnxTensorMetadata("output", TensorElementType.Float, [1, 4, 7]));

        var result = await new FixedModelLoader(new RecordingInspector(metadata)).LoadAsync(fixture.Root, "PersonPhone");

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.NotNull(result.Model);
        Assert.Equal(["person", "phone"], result.Model.Labels);
        Assert.Equal("PersonPhone", result.Model.Manifest.Purpose);
        Assert.StartsWith(Path.GetFullPath(fixture.Root), result.Model.ModelPath, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("anything")]
    [InlineData("../PersonPhone")]
    public async Task LoadAsync_PurposeIsNotOneOfTwoFixedPurposes_ReturnsPurposeUnsupported(string purpose)
    {
        using var fixture = new InferenceTestModel();

        var result = await new FixedModelLoader().LoadAsync(fixture.Root, purpose);

        Assert.Contains(result.Errors, error => error.Code == "PURPOSE_UNSUPPORTED");
    }

    [Fact]
    public void ResolveModelRoot_RelativePath_IsBasedOnExecutableDirectory()
    {
        var resolved = FixedModelLoader.ResolveModelRoot("Models");

        Assert.Equal(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Models")), resolved);
    }

    private sealed class RecordingInspector(OnnxModelMetadata? metadata = null) : IOnnxModelInspector
    {
        public bool WasCalled { get; private set; }

        public Task<OnnxModelMetadata> InspectAsync(string modelPath, CancellationToken cancellationToken = default)
        {
            WasCalled = true;
            return Task.FromResult(metadata ?? new OnnxModelMetadata(
                new OnnxTensorMetadata("input", TensorElementType.Float, [1, 3, 2, 2]),
                new OnnxTensorMetadata("output", TensorElementType.Float, [1, 3, 2, 2])));
        }
    }
}
