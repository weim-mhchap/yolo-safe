using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using YoloSafe.Infrastructure.Inference;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class OnnxModelInspectorTests
{
    [Fact]
    public async Task InspectAsync_RealOnnxGraph_ReturnsRuntimeInputAndOutputMetadata()
    {
        using var fixture = new InferenceTestModel();
        var modelPath = fixture.WriteIdentityModel([1, 3, 2, 2]);

        var metadata = await new OnnxModelInspector().InspectAsync(modelPath);

        Assert.Equal(new OnnxTensorMetadata("input", TensorElementType.Float, [1, 3, 2, 2]), metadata.Input);
        Assert.Equal(new OnnxTensorMetadata("output", TensorElementType.Float, [1, 3, 2, 2]), metadata.Output);
    }
}
