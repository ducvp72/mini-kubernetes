using MiniK8s.OpenApi.Logging;

namespace MiniK8s.OpenApi.Services;

// Pattern: Readiness Gate — flips /readyz to 503 on SIGTERM so Kubernetes drains traffic with zero drops.
public sealed class ReadinessState : IReadinessState, IDisposable
{
    private readonly ILogger<ReadinessState> _logger;
    private readonly CancellationTokenRegistration _stoppingRegistration;
    private int _isReady = 1;

    public ReadinessState(
        IHostApplicationLifetime applicationLifetime,
        ILogger<ReadinessState> logger)
    {
        ArgumentNullException.ThrowIfNull(applicationLifetime);
        ArgumentNullException.ThrowIfNull(logger);

        _logger = logger;
        _stoppingRegistration = applicationLifetime.ApplicationStopping.Register(
            static state => ((ReadinessState)state!).MarkNotReady(),
            this);
    }

    public bool IsReady => Volatile.Read(ref _isReady) == 1;

    public void MarkNotReady()
    {
        if (Interlocked.Exchange(ref _isReady, 0) == 1)
        {
            _logger.LogReadinessDraining();
        }
    }

    public void Dispose()
    {
        _stoppingRegistration.Dispose();
    }
}
