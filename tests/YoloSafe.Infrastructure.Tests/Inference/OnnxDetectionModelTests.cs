using Microsoft.ML.OnnxRuntime.Tensors;
using YoloSafe.Core.Configuration;
using YoloSafe.Infrastructure.Inference;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class OnnxDetectionModelTests
{
    [Fact]
    public async Task DetectAsync_RealOnnxSession_ReturnsDecodedDetectionAndLatencyHealth()
    {
        using var fixture = new InferenceTestModel();
        var modelPath = fixture.WriteYoloXConstantModel();
        var manifest = new FixedModelManifest
        {
            Purpose = "PersonPhone",
            Name = "constant",
            Version = "1.0.0",
            Decoder = "YOLOX",
            Input = new FixedModelInput
            {
                Name = "input",
                Width = 16,
                Height = 16,
                Layout = "NCHW",
                ColorOrder = "RGB",
                Scale = 1f / 255,
                Mean = [0, 0, 0],
                Std = [1, 1, 1]
            },
            Output = new FixedModelOutput
            {
                Name = "output",
                Dimensions = [1, 4, 7],
                Strides = [8]
            }
        };
        var descriptor = new FixedModelDescriptor(
            manifest,
            modelPath,
            "labels.txt",
            "LICENSE.txt",
            ["person", "phone"],
            "test",
            new OnnxModelMetadata(
                new OnnxTensorMetadata("input", TensorElementType.Float, [1, 3, 16, 16]),
                new OnnxTensorMetadata("output", TensorElementType.Float, [1, 4, 7])));
        using var model = new OnnxDetectionModel(descriptor, new InferenceOptions
        {
            Device = InferenceDevice.Cpu,
            InputWidth = 16,
            InputHeight = 16,
            ConfidenceThreshold = .5f
        });

        var detections = await model.DetectAsync(
            new RgbImageFrame(16, 16, new byte[16 * 16 * 3]),
            CancellationToken.None);

        var detection = Assert.Single(detections);
        Assert.Equal("person", detection.Label);
        Assert.True(model.Health.IsAvailable);
        Assert.Equal(InferenceDevice.Cpu, model.Health.Device);
        Assert.True(model.Health.Latency > TimeSpan.Zero);
    }
}
