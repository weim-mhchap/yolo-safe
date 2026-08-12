using Microsoft.ML.OnnxRuntime;
using YoloSafe.Core.Configuration;

namespace YoloSafe.Infrastructure.Inference;

public sealed record InferenceHealth(
    bool IsAvailable,
    InferenceDevice Device,
    bool IsFallback,
    string Reason,
    TimeSpan Latency);

public sealed class InferenceSessionResult : IDisposable
{
    public InferenceSessionResult(InferenceSession? session, InferenceHealth health)
    {
        Session = session;
        Health = health;
    }

    public InferenceSession? Session { get; }

    public InferenceHealth Health { get; }

    public void Dispose() => Session?.Dispose();
}

/// <summary>Creates CPU/CUDA sessions and reports an honest, display-safe fallback state.</summary>
public sealed class InferenceSessionFactory
{
    private readonly Action<SessionOptions> _configureCuda;

    public InferenceSessionFactory(Action<SessionOptions>? configureCuda = null) =>
        _configureCuda = configureCuda ?? (options => options.AppendExecutionProvider_CUDA(0));

    public InferenceSessionResult Create(string modelPath, InferenceOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(options);

        if (options.Device == InferenceDevice.Cpu)
        {
            return CreateCpu(modelPath, fallback: false, "CPU selected.");
        }

        try
        {
            using var sessionOptions = new SessionOptions();
            _configureCuda(sessionOptions);
            var session = new InferenceSession(modelPath, sessionOptions);
            return new InferenceSessionResult(
                session,
                new InferenceHealth(true, InferenceDevice.Cuda, false, "CUDA initialized.", TimeSpan.Zero));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var safeReason = $"CUDA initialization failed ({exception.GetType().Name}).";
            if (!options.AllowCpuFallback)
            {
                return new InferenceSessionResult(
                    null,
                    new InferenceHealth(false, InferenceDevice.Cuda, false, safeReason, TimeSpan.Zero));
            }
            return CreateCpu(modelPath, fallback: true, $"{safeReason} CPU fallback initialized.");
        }
    }

    private static InferenceSessionResult CreateCpu(string modelPath, bool fallback, string reason)
    {
        try
        {
            using var options = new SessionOptions();
            var session = new InferenceSession(modelPath, options);
            return new InferenceSessionResult(
                session,
                new InferenceHealth(true, InferenceDevice.Cpu, fallback, reason, TimeSpan.Zero));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new InferenceSessionResult(
                null,
                new InferenceHealth(
                    false,
                    InferenceDevice.Cpu,
                    fallback,
                    $"CPU initialization failed ({exception.GetType().Name}).",
                    TimeSpan.Zero));
        }
    }
}
