namespace YoloSafe.Infrastructure.Inference;

/// <summary>Read-only deployment manifest for one of the two fixed model directories.</summary>
public sealed record FixedModelManifest
{
    public string Purpose { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Version { get; init; } = string.Empty;

    public string ModelFile { get; init; } = string.Empty;

    public string LabelsFile { get; init; } = string.Empty;

    public string LicenseFile { get; init; } = string.Empty;

    public string Sha256 { get; init; } = string.Empty;

    public string Decoder { get; init; } = string.Empty;

    public string ValidationStatus { get; init; } = string.Empty;

    public string Source { get; init; } = string.Empty;

    public FixedModelInput Input { get; init; } = new();

    public FixedModelOutput Output { get; init; } = new();
}

public sealed record FixedModelInput
{
    public string Name { get; init; } = string.Empty;

    public int Width { get; init; }

    public int Height { get; init; }

    public string Layout { get; init; } = string.Empty;

    public string ColorOrder { get; init; } = string.Empty;

    public float Scale { get; init; }

    public float[] Mean { get; init; } = [];

    public float[] Std { get; init; } = [];
}

public sealed record FixedModelOutput
{
    public string Name { get; init; } = string.Empty;

    public int[] Dimensions { get; init; } = [];

    public int[] Strides { get; init; } = [];
}

public sealed record ModelValidationError(string Code, string Message);

public sealed record FixedModelDescriptor(
    FixedModelManifest Manifest,
    string ModelPath,
    string LabelsPath,
    string LicensePath,
    IReadOnlyList<string> Labels,
    string LicenseText,
    OnnxModelMetadata Metadata);

public sealed record FixedModelLoadResult(
    FixedModelDescriptor? Model,
    IReadOnlyList<ModelValidationError> Errors)
{
    public bool IsValid => Model is not null && Errors.Count == 0;
}
