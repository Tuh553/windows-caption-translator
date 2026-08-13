namespace WindowsCaptionTranslator.Services;

/// <summary>待翻译的字幕片段。<paramref name="IsComplete"/> 表示该句已由句末标点收尾。</summary>
/// <param name="Text">当前句的完整文本。</param>
/// <param name="IsComplete">句子是否已经说完。</param>
public sealed record CaptionUpdate(string Text, bool IsComplete);

/// <summary>
/// 把 Windows 实时字幕文本块的连续快照收敛成可翻译的句子。
///
/// 文本块整体会随语音识别不断追加和回改，同一句话在说完之前会被读到几十次。
/// 这里按句末标点定位当前句，只在句子内容真正变化时产出，
/// 并挡掉尚未成形的碎片，避免把单个假名当成一次翻译请求。
/// </summary>
public sealed class CaptionAggregator
{
    /// <summary>未收尾的句子至少要达到这个字节数才值得翻译，约合三个假名或汉字。</summary>
    public const int DefaultMinimumPendingBytes = 10;

    private readonly int _minimumPendingBytes;
    private readonly object _sync = new();
    private string _lastEmitted = string.Empty;

    public CaptionAggregator(int? minimumPendingBytes = null)
    {
        _minimumPendingBytes = minimumPendingBytes ?? DefaultMinimumPendingBytes;
    }

    /// <summary>喂入一次文本块快照，返回需要翻译的句子；无新内容时返回 <c>null</c>。</summary>
    public CaptionUpdate? Ingest(string? rawText)
    {
        var merged = CaptionTextNormalizer.MergeSoftLineBreaks(rawText);
        var sentence = CaptionSentenceSlicer.ExtractLatestSentence(merged);
        if (!HasTranslatableContent(sentence))
        {
            return null;
        }

        // 未收尾的句子还在增长，太短时先攒着，等它长到值得翻译再说。
        var isComplete = CaptionSentenceSlicer.EndsWithTerminator(sentence);
        if (!isComplete && CaptionSentenceSlicer.MeasureBytes(sentence) < _minimumPendingBytes)
        {
            return null;
        }

        lock (_sync)
        {
            if (string.Equals(sentence, _lastEmitted, StringComparison.Ordinal))
            {
                return null;
            }

            _lastEmitted = sentence;
        }

        return new CaptionUpdate(sentence, isComplete);
    }

    /// <summary>清空已产出记录，使下一次相同文本重新被视为新字幕。</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _lastEmitted = string.Empty;
        }
    }

    /// <summary>只由标点或空白构成的内容没有翻译价值，例如识别停顿产生的省略号。</summary>
    private static bool HasTranslatableContent(string sentence) =>
        sentence.Any(char.IsLetterOrDigit);
}
