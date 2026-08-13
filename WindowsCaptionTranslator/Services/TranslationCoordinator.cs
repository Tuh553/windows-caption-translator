using System.Diagnostics;
using WindowsCaptionTranslator.Abstractions;
using WindowsCaptionTranslator.Models;

namespace WindowsCaptionTranslator.Services;

public sealed class TranslationCoordinator : IAsyncDisposable
{
    public static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(700);
    public static readonly TimeSpan DefaultMaximumWait = TimeSpan.FromMilliseconds(2500);

    /// <summary>作为上下文一并发送的历史轮次数量。</summary>
    public const int ContextRounds = 3;

    private readonly ICaptionSource _captionSource;
    private readonly ITranslationService _translationService;
    private readonly TranslationHistory _history;
    private readonly IAppLogger _logger;
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _maximumWait;
    private readonly object _sync = new();
    private CancellationTokenSource? _lifetimeSource;
    private CancellationTokenSource? _debounceSource;
    private CancellationTokenSource? _requestSource;
    private Task? _processingTask;
    private CaptionSnapshot? _latestSnapshot;
    private long _latestVersion;
    private long _lastProcessedVersion;
    private DateTimeOffset? _burstStartedAt;
    private bool _requestInFlight;
    private bool _started;

    public TranslationCoordinator(
        ICaptionSource captionSource,
        ITranslationService translationService,
        TranslationHistory history,
        IAppLogger logger,
        TimeSpan? debounce = null,
        TimeSpan? maximumWait = null)
    {
        _captionSource = captionSource;
        _translationService = translationService;
        _history = history;
        _logger = logger;
        _debounce = debounce ?? DefaultDebounce;
        _maximumWait = maximumWait ?? DefaultMaximumWait;
    }

    public event EventHandler<TranslationResult>? TranslationCompleted;

    public event EventHandler<PipelineStatus>? StatusChanged;

    public bool IsPaused { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _lifetimeSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _captionSource.CaptionChanged += OnCaptionChanged;
        await _captionSource.StartAsync(_lifetimeSource.Token).ConfigureAwait(false);
        PublishStatus(PipelineState.Idle, "等待字幕");
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        _captionSource.CaptionChanged -= OnCaptionChanged;
        CancelAllWork();
        _lifetimeSource?.Cancel();
        await _captionSource.StopAsync(cancellationToken).ConfigureAwait(false);

        Task? processingTask;
        lock (_sync)
        {
            processingTask = _processingTask;
        }

        if (processingTask is not null)
        {
            try
            {
                await processingTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
        }

        _lifetimeSource?.Dispose();
        _lifetimeSource = null;
    }

    public void SetPaused(bool paused)
    {
        if (IsPaused == paused)
        {
            return;
        }

        IsPaused = paused;
        if (paused)
        {
            CancelAllWork();
            PublishStatus(PipelineState.Paused, "已暂停");
            return;
        }

        ScheduleLatest();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await _captionSource.DisposeAsync().ConfigureAwait(false);
    }

    private void OnCaptionChanged(object? sender, CaptionSnapshot snapshot)
    {
        lock (_sync)
        {
            if (snapshot.Version <= _latestVersion)
            {
                return;
            }

            _latestVersion = snapshot.Version;
            _latestSnapshot = snapshot;
            _burstStartedAt ??= DateTimeOffset.UtcNow;
        }

        _logger.Info("pipeline_caption_received", new Dictionary<string, object?>
        {
            ["version"] = snapshot.Version,
            ["textLength"] = snapshot.Text.Length,
            ["paused"] = IsPaused
        });

        // 文本去重已下沉到字幕源的 CaptionAggregator，能到这里的都是内容变化过的句子。
        if (IsPaused)
        {
            return;
        }

        ScheduleLatest();
    }

    private void ScheduleLatest()
    {
        CaptionSnapshot? snapshot;
        CancellationToken debounceToken;
        lock (_sync)
        {
            snapshot = _latestSnapshot;
            if (!_started || IsPaused || snapshot is null || snapshot.Version <= _lastProcessedVersion)
            {
                return;
            }

            if (_requestInFlight)
            {
                PublishStatus(PipelineState.Translating, "正在翻译，已保留最新字幕");
                return;
            }

            _debounceSource?.Cancel();
            _debounceSource?.Dispose();
            _debounceSource = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeSource?.Token ?? CancellationToken.None);
            debounceToken = _debounceSource.Token;
            _processingTask = DebounceAndTranslateAsync(snapshot, debounceToken);
        }

        PublishStatus(PipelineState.WaitingForStableText, "等待字幕稳定");
    }

    private async Task DebounceAndTranslateAsync(
        CaptionSnapshot scheduledSnapshot,
        CancellationToken debounceToken)
    {
        var ownsRequest = false;
        try
        {
            await Task.Delay(GetNextDelay(scheduledSnapshot), debounceToken).ConfigureAwait(false);

            CaptionSnapshot snapshot;
            CancellationToken requestToken;
            lock (_sync)
            {
                if (!_started || IsPaused || _latestSnapshot is null)
                {
                    return;
                }

                snapshot = _latestSnapshot;
                if (snapshot.Version <= _lastProcessedVersion)
                {
                    return;
                }

                _requestInFlight = true;
                ownsRequest = true;
                _lastProcessedVersion = snapshot.Version;
                _requestSource?.Dispose();
                _requestSource = CancellationTokenSource.CreateLinkedTokenSource(
                    _lifetimeSource?.Token ?? CancellationToken.None);
                requestToken = _requestSource.Token;
                _burstStartedAt = null;
            }

            await TranslateOneAsync(snapshot, requestToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (debounceToken.IsCancellationRequested)
        {
        }
        finally
        {
            var shouldScheduleLatest = false;
            lock (_sync)
            {
                if (ownsRequest)
                {
                    _requestInFlight = false;
                    _requestSource?.Dispose();
                    _requestSource = null;
                }

                shouldScheduleLatest = ownsRequest &&
                    _started &&
                    !IsPaused &&
                    _latestSnapshot is not null &&
                    _latestSnapshot.Version > _lastProcessedVersion;
            }

            if (shouldScheduleLatest)
            {
                ScheduleLatest();
            }
        }
    }

    private async Task TranslateOneAsync(CaptionSnapshot snapshot, CancellationToken cancellationToken)
    {
        try
        {
            PublishStatus(PipelineState.Translating, "正在翻译");
            if (_history.TryGet(snapshot.Text, out var cached) && cached is not null)
            {
                PublishIfLatest(snapshot, cached with
                {
                    SourceVersion = snapshot.Version,
                    Duration = TimeSpan.Zero,
                    CompletedAt = DateTimeOffset.Now
                });
                return;
            }

            _logger.Info("translation_request_started", new Dictionary<string, object?>
            {
                ["version"] = snapshot.Version,
                ["textLength"] = snapshot.Text.Length,
                ["isComplete"] = snapshot.IsComplete
            });
            var stopwatch = Stopwatch.StartNew();
            var translatedText = await _translationService
                .TranslateAsync(
                    snapshot.Text,
                    _history.GetRecentExchanges(ContextRounds),
                    cancellationToken,
                    () => IsLatest(snapshot))
                .ConfigureAwait(false);
            stopwatch.Stop();
            PublishIfLatest(snapshot, new TranslationResult(
                snapshot.Version,
                snapshot.Text,
                translatedText,
                stopwatch.Elapsed,
                DateTimeOffset.Now));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _logger.Error("translation_failed", exception, new Dictionary<string, object?>
            {
                ["errorType"] = exception.GetType().Name,
                ["operation"] = "translate",
                ["version"] = snapshot.Version,
                ["reason"] = IsLatest(snapshot) ? "latest" : "superseded"
            });
            if (IsLatest(snapshot) && !IsPaused)
            {
                PublishStatus(PipelineState.Error, exception.Message);
            }
        }
    }

    private void PublishIfLatest(CaptionSnapshot snapshot, TranslationResult result)
    {
        if (!IsLatest(snapshot) || IsPaused)
        {
            _logger.Info("translation_result_discarded", new Dictionary<string, object?>
            {
                ["version"] = snapshot.Version,
                ["reason"] = IsPaused ? "paused" : "superseded"
            });
            return;
        }

        _history.Add(result);
        TranslationCompleted?.Invoke(this, result);
        PublishStatus(PipelineState.Idle, "等待字幕");
    }

    private bool IsLatest(CaptionSnapshot snapshot) =>
        snapshot.Version == Interlocked.Read(ref _latestVersion);

    private TimeSpan GetNextDelay(CaptionSnapshot snapshot)
    {
        // 句子已由句末标点收尾，不会再变，没有必要等字幕稳定。
        if (snapshot.IsComplete)
        {
            return TimeSpan.Zero;
        }

        lock (_sync)
        {
            var elapsed = _burstStartedAt is null
                ? TimeSpan.Zero
                : DateTimeOffset.UtcNow - _burstStartedAt.Value;
            var remaining = _maximumWait - elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return TimeSpan.Zero;
            }

            return remaining < _debounce ? remaining : _debounce;
        }
    }

    private void CancelAllWork()
    {
        lock (_sync)
        {
            _debounceSource?.Cancel();
            _debounceSource?.Dispose();
            _debounceSource = null;
            _requestSource?.Cancel();
        }
    }

    private void PublishStatus(PipelineState state, string message) =>
        StatusChanged?.Invoke(this, new PipelineStatus(state, message));
}
