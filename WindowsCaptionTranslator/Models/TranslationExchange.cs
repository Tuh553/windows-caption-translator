namespace WindowsCaptionTranslator.Models;

/// <summary>一轮已完成的翻译，作为后续请求的上下文，帮助模型保持人称、术语和语气一致。</summary>
public sealed record TranslationExchange(string SourceText, string TranslatedText);
