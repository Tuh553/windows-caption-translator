namespace WindowsCaptionTranslator.Models;

public sealed record TranslationResult(
    long SourceVersion,
    string SourceText,
    string TranslatedText,
    TimeSpan Duration,
    DateTimeOffset CompletedAt);
