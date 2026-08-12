using YoloSafe.Infrastructure.Storage;

namespace YoloSafe.App.Services;

public sealed class RetentionScheduler : IShutdownStep
{
    private readonly RetentionService _service;
    private readonly Func<int> _retentionDays;
    private readonly CancellationTokenSource _cancellation = new();
    private Task? _worker;

    public RetentionScheduler(RetentionService service, Func<int> retentionDays)
    {
        _service = service;
        _retentionDays = retentionDays;
    }

    public void Start() => _worker ??= Task.Run(RunAsync);

    private async Task RunAsync()
    {
        try
        {
            await _service.RunOnceAsync(DateTimeOffset.UtcNow, _retentionDays(), _cancellation.Token);
            using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
            while (await timer.WaitForNextTickAsync(_cancellation.Token))
                await _service.RunOnceAsync(DateTimeOffset.UtcNow, _retentionDays(), _cancellation.Token);
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested) { }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        _cancellation.Cancel();
        if (_worker is not null) await _worker.WaitAsync(cancellationToken);
        _cancellation.Dispose();
    }
}

public sealed class DatabaseShutdownStep : IShutdownStep
{
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
