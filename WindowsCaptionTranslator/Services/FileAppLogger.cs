using System.Text.Json;
using WindowsCaptionTranslator.Abstractions;

namespace WindowsCaptionTranslator.Services;

public sealed class FileAppLogger : IAppLogger
{
    private static readonly HashSet<string> AllowedProperties = new(StringComparer.Ordinal)
    {
        "statusCode", "durationMs", "attempt", "state", "errorType", "operation",
        "version", "textLength", "isComplete", "reason", "paused"
    };

    private readonly string _logPath;
    private readonly object _sync = new();

    public FileAppLogger(string rootDirectory)
    {
        Directory.CreateDirectory(rootDirectory);
        _logPath = Path.Combine(rootDirectory, "app.log");
    }

    public void Info(string eventName, IReadOnlyDictionary<string, object?>? properties = null) =>
        Write("info", eventName, null, properties);

    public void Error(string eventName, Exception exception, IReadOnlyDictionary<string, object?>? properties = null) =>
        Write("error", eventName, exception.GetType().Name, properties);

    private void Write(
        string level,
        string eventName,
        string? errorType,
        IReadOnlyDictionary<string, object?>? properties)
    {
        var safeProperties = properties?
            .Where(pair => AllowedProperties.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        var entry = new
        {
            timestamp = DateTimeOffset.UtcNow,
            level,
            eventName,
            errorType,
            properties = safeProperties
        };

        lock (_sync)
        {
            File.AppendAllText(_logPath, JsonSerializer.Serialize(entry) + Environment.NewLine);
        }
    }
}
