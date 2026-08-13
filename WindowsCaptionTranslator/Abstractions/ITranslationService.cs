using WindowsCaptionTranslator.Models;

namespace WindowsCaptionTranslator.Abstractions;

public interface ITranslationService
{
    /// <param name="context">最近几轮已完成的翻译，按时间正序，用于维持上下文一致。</param>
    Task<string> TranslateAsync(
        string text,
        IReadOnlyList<TranslationExchange> context,
        CancellationToken cancellationToken,
        Func<bool>? retryAllowed = null);

    Task TestConnectionAsync(CancellationToken cancellationToken);
}
