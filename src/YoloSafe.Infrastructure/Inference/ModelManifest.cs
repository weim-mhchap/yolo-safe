namespace YoloSafe.Infrastructure.Inference;

/// <summary>Reviewed, portable metadata required for every offline model package.</summary>
public sealed record ModelManifest(
    Guid PackageId,
    string Purpose,
    string Name,
    string Version,
    string OnnxPath,
    string LabelsPath,
    string LicensePath,
    string Sha256,
    string License,
    string Source,
    string Decoder,
    string OutputContract,
    string InputName,
    IReadOnlyList<long> InputShape,
    string OutputName,
    IReadOnlyList<long> OutputShape,
    string ValidationStatus,
    string DatasetCaveats,
    string ThirdPartyNotices);

/// <summary>Metadata obtained from a real ONNX graph inspector.</summary>
public sealed record OnnxModelMetadata(
    string InputName,
    IReadOnlyList<long> InputShape,
    string OutputName,
    IReadOnlyList<long> OutputShape,
    string OutputContract);

/// <summary>
/// Replaceable seam for Task 7's ONNX Runtime metadata implementation. Task 6 deliberately does not
/// infer graph metadata from arbitrary bytes.
/// </summary>
public interface IOnnxModelInspector
{
    Task<OnnxModelMetadata> InspectAsync(string onnxPath, CancellationToken cancellationToken = default);
}

public sealed record ModelPackageValidationError(string Code, string Message);

public sealed record ModelPackageValidationResult(
    ModelManifest? Manifest,
    IReadOnlyList<ModelPackageValidationError> Errors,
    bool IsProductionReady)
{
    public bool IsValid => Errors.Count == 0;
}

public sealed record ImportedModelPackage(
    ModelManifest Manifest,
    Core.Configuration.ModelPackageConfiguration Configuration,
    string PackageDirectory);

public sealed class ModelPackageValidationException : Exception
{
    public ModelPackageValidationException(ModelPackageValidationResult result)
        : base("The model package failed validation: " + string.Join(", ", result.Errors.Select(error => error.Code))) =>
        Result = result;

    public ModelPackageValidationResult Result { get; }
}
