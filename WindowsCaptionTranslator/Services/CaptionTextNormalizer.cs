using System.Text;
using System.Text.RegularExpressions;

namespace WindowsCaptionTranslator.Services;

public static partial class CaptionTextNormalizer
{
    private static readonly HashSet<string> IgnoredLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "实时字幕", "Live captions", "设置", "Settings", "关闭", "Close",
        "最小化", "Minimize", "更多", "More", "麦克风", "Microphone"
    };

    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var lines = text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => WhitespaceRegex().Replace(line, " ").Trim())
            .Where(line => line.Length > 0 && !IgnoredLabels.Contains(line));

        return string.Join("\n", lines).Trim();
    }

    /// <summary>
    /// 合并软折行。Windows 实时字幕按显示宽度插入换行，在日语下尤其频繁，
    /// 这些换行不是句子边界；直接按行切分会把一句话拆成互不相干的碎片。
    ///
    /// 不按行长度猜测句子边界：实测一段字幕的 14 行里只有 3 行以句号收尾，
    /// 其余长行结尾都是助词或词中假名。实时字幕会在句子真正结束处输出句号，
    /// 那才是唯一可靠的信号，所以这里只做拼接（西文补空格避免单词粘连）。
    /// </summary>
    public static string MergeSoftLineBreaks(string? text)
    {
        var normalized = Normalize(text);
        if (normalized.Length == 0 || !normalized.Contains('\n', StringComparison.Ordinal))
        {
            return normalized;
        }

        var lines = normalized.Split('\n');
        var builder = new StringBuilder(normalized.Length + lines.Length);
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            builder.Append(line);
            if (index == lines.Length - 1 || line.Length == 0)
            {
                continue;
            }

            if (!IsCjkChar(line[^1]))
            {
                builder.Append(' ');
            }
        }

        return builder.ToString();
    }

    public static bool IsCjkChar(char value) =>
        value is >= '、' and <= '〿' or   // 中日标点（U+3000 表意空格已被空白规整清除）
            >= '぀' and <= 'ゟ' or        // 平假名
            >= '゠' and <= 'ヿ' or        // 片假名
            >= '㐀' and <= '䶿' or        // 扩展 A 区汉字
            >= '一' and <= '鿿' or        // 基本区汉字
            >= '！' and <= '｠';          // 全角符号

    [GeneratedRegex(@"[\t\p{Zs}]+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();
}
