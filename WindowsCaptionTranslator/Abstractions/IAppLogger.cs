namespace WindowsCaptionTranslator.Abstractions;

public interface IAppLogger
{
    void Info(string eventName, IReadOnlyDictionary<string, object?>? properties = null);

    void Error(string eventName, Exception exception, IReadOnlyDictionary<string, object?>? properties = null);
}
