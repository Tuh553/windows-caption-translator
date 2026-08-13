namespace WindowsCaptionTranslator.Models;

/// <param name="IsComplete">该句是否已由句末标点收尾，收尾的句子不必再等字幕稳定。</param>
public sealed record CaptionSnapshot(
    long Version,
    string Text,
    DateTimeOffset CapturedAt,
    bool IsComplete = false);
