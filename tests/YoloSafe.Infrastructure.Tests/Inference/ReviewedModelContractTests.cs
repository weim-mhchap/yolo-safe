using YoloSafe.Core.Configuration;
using YoloSafe.Infrastructure.Inference;
using Xunit.Sdk;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class ReviewedModelContractTests
{
    [Theory]
    [ReviewedModelData("PersonPhone")]
    [ReviewedModelData("SafetyHelmet")]
    [Trait("Category", "ModelContract")]
    public async Task ReviewedLocalModel_LoadsAndCreatesCpuSession(string purpose)
    {
        var modelRoot = ReviewedModelDataAttribute.FindModelRoot();

        var load = await new FixedModelLoader().LoadAsync(modelRoot, purpose);

        Assert.True(load.IsValid, string.Join(Environment.NewLine, load.Errors.Select(error => $"{error.Code}: {error.Message}")));
        Assert.NotNull(load.Model);
        using var session = new InferenceSessionFactory().Create(
            load.Model.ModelPath,
            new InferenceOptions { Device = InferenceDevice.Cpu });
        Assert.True(session.Health.IsAvailable, session.Health.Reason);
        Assert.NotNull(session.Session);
    }

    [Theory]
    [ReviewedModelData("PersonPhone")]
    [ReviewedModelData("SafetyHelmet")]
    [Trait("Category", "ModelContract")]
    public async Task ReviewedLocalModel_RunsCpuInference(string purpose)
    {
        var load = await new FixedModelLoader().LoadAsync(ReviewedModelDataAttribute.FindModelRoot(), purpose);
        Assert.True(load.IsValid, string.Join(Environment.NewLine, load.Errors.Select(error => $"{error.Code}: {error.Message}")));

        using var model = new OnnxDetectionModel(load.Model!, new InferenceOptions
        {
            Device = InferenceDevice.Cpu,
            ConfidenceThreshold = .99f
        });
        var pixels = new byte[320 * 240 * 3];
        var detections = await model.DetectAsync(new RgbImageFrame(320, 240, pixels), CancellationToken.None);

        Assert.NotNull(detections);
        Assert.True(model.Health.IsAvailable, model.Health.Reason);
    }
}

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ReviewedModelDataAttribute : DataAttribute
{
    private readonly string _purpose;

    public ReviewedModelDataAttribute(string purpose)
    {
        _purpose = purpose;
        var modelDirectory = Path.Combine(FindModelRoot(), purpose);
        if (!File.Exists(Path.Combine(modelDirectory, "model.onnx")) ||
            !File.Exists(Path.Combine(modelDirectory, "manifest.json")) ||
            !File.Exists(Path.Combine(modelDirectory, "labels.txt")) ||
            !File.Exists(Path.Combine(modelDirectory, "LICENSE.txt")))
        {
            Skip = $"Reviewed local model files are absent from Models/{purpose}.";
        }
    }

    public override IEnumerable<object[]> GetData(System.Reflection.MethodInfo testMethod) =>
        [[_purpose]];

    internal static string FindModelRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "YoloSafe.sln")))
            {
                return Path.Combine(directory.FullName, "Models");
            }
            directory = directory.Parent;
        }
        return Path.Combine(AppContext.BaseDirectory, "Models");
    }
}
