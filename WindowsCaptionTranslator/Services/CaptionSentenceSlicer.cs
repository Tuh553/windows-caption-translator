using System.Text;

namespace WindowsCaptionTranslator.Services;

/// <summary>
/// 从 Windows 实时字幕的滚动文本中切出当前正在说的那一句。
/// 文本块是一整段会被语音识别持续追加和回改的内容，句子边界只能靠句末标点判断，
/// 不能按显示折行切分——实时字幕在日语下会按显示宽度大量插入换行。
/// </summary>
public static class CaptionSentenceSlicer
{
    private static readonly char[] Terminators = ".?!。？！…".ToCharArray();

    public static bool IsTerminator(char value) => Array.IndexOf(Terminators, value) >= 0;

    public static bool EndsWithTerminator(string? text) =>
        !string.IsNullOrEmpty(text) && IsTerminator(text[^1]);

    public static int MeasureBytes(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);

    /// <summary>
    /// 取全文中最后一个句末标点之后的内容。返回的句子可能尚未说完，
    /// 调用方用 <see cref="EndsWithTerminator"/> 判断它是否已经收尾。
    /// </summary>
    public static string ExtractLatestSentence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        var boundary = FindSentenceStart(trimmed, trimmed.Length);
        return trimmed[(boundary + 1)..].Trim();
    }

    /// <summary>
    /// 在 <c>text[0..end]</c> 内查找当前句起始处的句末标点下标，找不到时返回 -1。
    /// 结尾处连续的标点（例如省略号写成三个句点）同属当前句的收尾，整体跳过，
    /// 否则会切出一个只剩标点的“句子”。
    /// </summary>
    private static int FindSentenceStart(string text, int end)
    {
        var searchEnd = end;
        while (searchEnd > 0 && IsTerminator(text[searchEnd - 1]))
        {
            searchEnd--;
        }

        return text.AsSpan(0, searchEnd).LastIndexOfAny(Terminators);
    }
}
