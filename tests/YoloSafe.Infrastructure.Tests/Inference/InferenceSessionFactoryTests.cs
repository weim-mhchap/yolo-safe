using Microsoft.ML.OnnxRuntime;
using YoloSafe.Core.Configuration;
using YoloSafe.Infrastructure.Inference;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class InferenceSessionFactoryTests
{
    [Fact]
    public void Create_CudaInitializationFailsWithFallbackEnabled_ReturnsCpuSessionAndHealthReason()
    {
        using var fixture = new InferenceTestModel();
        var modelPath = fixture.WriteIdentityModel([1, 3, 2, 2]);
        var factory = new InferenceSessionFactory(_ => throw new CudaProbeException("CUDA secret path details"));

        using var result = factory.Create(modelPath, new InferenceOptions
        {
            Device = InferenceDevice.Cuda,
            AllowCpuFallback = true
        });

        Assert.NotNull(result.Session);
        Assert.True(result.Health.IsAvailable);
        Assert.Equal(InferenceDevice.Cpu, result.Health.Device);
        Assert.True(result.Health.IsFallback);
        Assert.Contains(nameof(CudaProbeException), result.Health.Reason);
        Assert.DoesNotContain("secret path", result.Health.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Create_CpuDevice_DoesNotProbeCuda()
    {
        using var fixture = new InferenceTestModel();
        var modelPath = fixture.WriteIdentityModel([1, 3, 2, 2]);
        var cudaCalls = 0;
        var factory = new InferenceSessionFactory(_ => cudaCalls++);

        using var result = factory.Create(modelPath, new InferenceOptions { Device = InferenceDevice.Cpu });

        Assert.NotNull(result.Session);
        Assert.Equal(0, cudaCalls);
        Assert.Equal(InferenceDevice.Cpu, result.Health.Device);
        Assert.False(result.Health.IsFallback);
    }

    [Fact]
    public void Create_CudaInitializationFailsAndFallbackDisabled_ReturnsUnavailableHealthWithoutThrowing()
    {
        using var fixture = new InferenceTestModel();
        var modelPath = fixture.WriteIdentityModel([1, 3, 2, 2]);
        var factory = new InferenceSessionFactory(_ => throw new InvalidOperationException("unavailable"));

        using var result = factory.Create(modelPath, new InferenceOptions
        {
            Device = InferenceDevice.Cuda,
            AllowCpuFallback = false
        });

        Assert.Null(result.Session);
        Assert.False(result.Health.IsAvailable);
        Assert.Equal(InferenceDevice.Cuda, result.Health.Device);
        Assert.Contains(nameof(InvalidOperationException), result.Health.Reason);
    }

    private sealed class CudaProbeException(string message) : Exception(message);
}
