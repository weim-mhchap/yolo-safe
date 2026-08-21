using System.Diagnostics;
using System.Globalization;

namespace YoloSafe.Server.Services;

/// <summary>
/// Provides process-lifetime and NVIDIA GPU metrics for the wallboard. GPU sampling is cached so the
/// monitoring broadcast loop does not start an external process every two seconds.
/// </summary>
public sealed class SystemMetricsService(ILogger<SystemMetricsService> logger)
{
    private static readonly TimeSpan GpuSampleLifetime = TimeSpan.FromSeconds(10);
    private readonly long _startedAt = Environment.TickCount64;
    private readonly SemaphoreSlim _sampleGate = new(1, 1);
    private GpuMetricsSnapshot _gpu = GpuMetricsSnapshot.Unavailable("未检测到 NVIDIA GPU 指标");
    private DateTimeOffset _lastGpuSampleAt = DateTimeOffset.MinValue;

    public long UptimeSeconds => Math.Max(0, (Environment.TickCount64 - _startedAt) / 1000);

    public async Task<GpuMetricsSnapshot> GetGpuMetricsAsync(CancellationToken cancellationToken)
    {
        if (DateTimeOffset.UtcNow - _lastGpuSampleAt < GpuSampleLifetime) return _gpu;

        await _sampleGate.WaitAsync(cancellationToken);
        try
        {
            if (DateTimeOffset.UtcNow - _lastGpuSampleAt < GpuSampleLifetime) return _gpu;
            _gpu = await SampleNvidiaGpuAsync(cancellationToken);
            _lastGpuSampleAt = DateTimeOffset.UtcNow;
            return _gpu;
        }
        finally
        {
            _sampleGate.Release();
        }
    }

    private async Task<GpuMetricsSnapshot> SampleNvidiaGpuAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "nvidia-smi",
                    Arguments = "--query-gpu=utilization.gpu,memory.used,memory.total --format=csv,noheader,nounits",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };

            if (!process.Start()) return GpuMetricsSnapshot.Unavailable("nvidia-smi 无法启动");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                throw;
            }
            var output = await outputTask;
            var error = await errorTask;

            if (process.ExitCode != 0)
                return GpuMetricsSnapshot.Unavailable(string.IsNullOrWhiteSpace(error) ? "nvidia-smi 返回错误" : error.Trim());

            var samples = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(ParseGpuLine)
                .Where(sample => sample is not null)
                .Select(sample => sample!.Value)
                .ToArray();
            if (samples.Length == 0) return GpuMetricsSnapshot.Unavailable("nvidia-smi 未返回有效指标");

            return new GpuMetricsSnapshot(
                true,
                Math.Clamp(samples.Average(sample => sample.Load), 0, 100),
                samples.Sum(sample => sample.MemoryUsedMb),
                samples.Sum(sample => sample.MemoryTotalMb),
                $"已采集 {samples.Length} 块 NVIDIA GPU");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("NVIDIA GPU metric collection timed out.");
            return GpuMetricsSnapshot.Unavailable("GPU 指标采集超时");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogDebug(exception, "NVIDIA GPU metrics are unavailable.");
            return GpuMetricsSnapshot.Unavailable("未安装 NVIDIA 驱动或 nvidia-smi 不可用");
        }
    }

    private static (double Load, long MemoryUsedMb, long MemoryTotalMb)? ParseGpuLine(string line)
    {
        var parts = line.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 3 ||
            !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var load) ||
            !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var used) ||
            !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var total)) return null;
        return (load, used, total);
    }
}

public sealed record GpuMetricsSnapshot(
    bool Available,
    double LoadPercent,
    long MemoryUsedMb,
    long MemoryTotalMb,
    string Detail)
{
    public static GpuMetricsSnapshot Unavailable(string detail) => new(false, 0, 0, 0, detail);
}
