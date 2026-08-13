using WindowsCaptionTranslator.Models;

namespace WindowsCaptionTranslator.Abstractions;

public interface ICaptionSource : IAsyncDisposable
{
    event EventHandler<CaptionSnapshot>? CaptionChanged;

    event EventHandler<CaptionSourceStatus>? StatusChanged;

    CaptionSourceStatus CurrentStatus { get; }

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);

    Task<string> DiagnoseAsync(CancellationToken cancellationToken = default);
}
