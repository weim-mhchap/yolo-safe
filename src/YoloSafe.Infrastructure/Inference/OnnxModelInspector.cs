using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace YoloSafe.Infrastructure.Inference;

public interface IOnnxModelInspector
{
    Task<OnnxModelMetadata> InspectAsync(string modelPath, CancellationToken cancellationToken = default);
}

public sealed class OnnxTensorMetadata : IEquatable<OnnxTensorMetadata>
{
    public OnnxTensorMetadata(string name, TensorElementType elementType, IEnumerable<int> dimensions)
    {
        Name = name;
        ElementType = elementType;
        Dimensions = dimensions.ToArray();
    }

    public string Name { get; }

    public TensorElementType ElementType { get; }

    public IReadOnlyList<int> Dimensions { get; }

    public bool Equals(OnnxTensorMetadata? other) =>
        other is not null &&
        string.Equals(Name, other.Name, StringComparison.Ordinal) &&
        ElementType == other.ElementType &&
        Dimensions.SequenceEqual(other.Dimensions);

    public override bool Equals(object? obj) => Equals(obj as OnnxTensorMetadata);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(ElementType);
        foreach (var dimension in Dimensions)
        {
            hash.Add(dimension);
        }
        return hash.ToHashCode();
    }
}

public sealed record OnnxModelMetadata(OnnxTensorMetadata Input, OnnxTensorMetadata Output);

/// <summary>Reads the graph contract through ONNX Runtime rather than trusting manifest text.</summary>
public sealed class OnnxModelInspector : IOnnxModelInspector
{
    public Task<OnnxModelMetadata> InspectAsync(string modelPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var options = new SessionOptions();
        using var session = new InferenceSession(modelPath, options);
        cancellationToken.ThrowIfCancellationRequested();

        if (session.InputMetadata.Count != 1 || session.OutputMetadata.Count != 1)
        {
            throw new InvalidDataException("The MVP runtime requires exactly one ONNX input and one ONNX output.");
        }

        var input = session.InputMetadata.Single();
        var output = session.OutputMetadata.Single();
        return Task.FromResult(new OnnxModelMetadata(ToContract(input), ToContract(output)));
    }

    private static OnnxTensorMetadata ToContract(KeyValuePair<string, NodeMetadata> metadata) =>
        new(metadata.Key, metadata.Value.ElementDataType, metadata.Value.Dimensions);
}
