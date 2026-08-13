using WindowsCaptionTranslator.Models;

namespace WindowsCaptionTranslator.Services;

public sealed class TranslationHistory
{
    public const int Capacity = 100;
    private readonly LinkedList<TranslationResult> _items = new();
    private readonly Dictionary<string, TranslationResult> _cache = new(StringComparer.Ordinal);
    private readonly object _sync = new();

    public event EventHandler? Changed;

    public IReadOnlyList<TranslationResult> Items
    {
        get
        {
            lock (_sync)
            {
                return _items.Reverse().ToArray();
            }
        }
    }

    public bool TryGet(string sourceText, out TranslationResult? result)
    {
        lock (_sync)
        {
            return _cache.TryGetValue(sourceText, out result);
        }
    }

    /// <summary>取最近若干轮翻译，按时间正序，供下一次请求作为上下文。</summary>
    public IReadOnlyList<TranslationExchange> GetRecentExchanges(int count)
    {
        if (count <= 0)
        {
            return Array.Empty<TranslationExchange>();
        }

        lock (_sync)
        {
            return _items
                .Skip(Math.Max(0, _items.Count - count))
                .Select(item => new TranslationExchange(item.SourceText, item.TranslatedText))
                .ToArray();
        }
    }

    public void Add(TranslationResult result)
    {
        lock (_sync)
        {
            if (_cache.TryGetValue(result.SourceText, out var existing))
            {
                _items.Remove(existing);
            }

            _items.AddLast(result);
            _cache[result.SourceText] = result;

            while (_items.Count > Capacity)
            {
                var oldest = _items.First!.Value;
                _items.RemoveFirst();
                if (ReferenceEquals(_cache.GetValueOrDefault(oldest.SourceText), oldest))
                {
                    _cache.Remove(oldest.SourceText);
                }
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
