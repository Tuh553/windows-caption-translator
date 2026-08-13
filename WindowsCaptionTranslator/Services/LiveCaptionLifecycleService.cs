using WindowsCaptionTranslator.Abstractions;

namespace WindowsCaptionTranslator.Services;

public sealed class LiveCaptionLifecycleService : IAsyncDisposable
{
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan DefaultStartupTimeout = TimeSpan.FromSeconds(8);
    private const int DefaultMissingConfirmationCount = 3;
    private readonly ILiveCaptionProcessGateway _gateway;
    private readonly IAppLogger _logger;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _startupTimeout;
    private readonly int _missingConfirmationCount;
    private readonly object _sync = new();
    private CancellationTokenSource? _lifetimeSource;
    private Task? _monitorTask;

    public LiveCaptionLifecycleService(IAppLogger logger)
        : this(
            new SystemLiveCaptionProcessGateway(),
            logger,
            DefaultPollInterval,
            DefaultStartupTimeout,
            DefaultMissingConfirmationCount)
    {
    }

    internal LiveCaptionLifecycleService(
        ILiveCaptionProcessGateway gateway,
        IAppLogger logger,
        TimeSpan pollInterval,
        TimeSpan startupTimeout,
        int missingConfirmationCount)
    {
        if (missingConfirmationCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(missingConfirmationCount));
        }

        _gateway = gateway;
        _logger = logger;
        _pollInterval = pollInterval;
        _startupTimeout = startupTimeout;
        _missingConfirmationCount = missingConfirmationCount;
    }

    public event EventHandler? LiveCaptionsClosed;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_monitorTask is not null)
            {
                return;
            }
        }

        if (!_gateway.IsRunning())
        {
            _logger.Info("live_captions_start_requested", new Dictionary<string, object?>
            {
                ["operation"] = "start_live_captions"
            });
            _gateway.Start();
        }

        var deadline = DateTimeOffset.UtcNow + _startupTimeout;
        while (!_gateway.IsRunning())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("Windows 实时字幕未能在 8 秒内启动。");
            }

            await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
        }

        lock (_sync)
        {
            if (_monitorTask is not null)
            {
                return;
            }

            _lifetimeSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _monitorTask = Task.Run(
                () => MonitorAsync(_lifetimeSource.Token),
                _lifetimeSource.Token);
        }
    }

    public async Task StopAsync(bool closeLiveCaptions, CancellationToken cancellationToken = default)
    {
        Task? monitorTask;
        lock (_sync)
        {
            monitorTask = _monitorTask;
            _lifetimeSource?.Cancel();
        }

        if (monitorTask is not null)
        {
            try
            {
                await monitorTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
        }

        lock (_sync)
        {
            _monitorTask = null;
            _lifetimeSource?.Dispose();
            _lifetimeSource = null;
        }

        if (closeLiveCaptions)
        {
            _logger.Info("live_captions_close_requested", new Dictionary<string, object?>
            {
                ["operation"] = "close_live_captions"
            });
            await _gateway.CloseAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync(closeLiveCaptions: true).ConfigureAwait(false);

    private async Task MonitorAsync(CancellationToken cancellationToken)
    {
        var consecutiveMissingChecks = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            if (_gateway.IsRunning())
            {
                consecutiveMissingChecks = 0;
            }
            else if (++consecutiveMissingChecks >= _missingConfirmationCount)
            {
                _logger.Info("live_captions_closed", new Dictionary<string, object?>
                {
                    ["state"] = "closed"
                });
                LiveCaptionsClosed?.Invoke(this, EventArgs.Empty);
                return;
            }

            try
            {
                await Task.Delay(_pollInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }
}
