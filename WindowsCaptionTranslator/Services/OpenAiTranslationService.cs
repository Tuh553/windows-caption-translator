using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using WindowsCaptionTranslator.Abstractions;
using WindowsCaptionTranslator.Models;

namespace WindowsCaptionTranslator.Services;

public sealed class OpenAiTranslationService : ITranslationService
{
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(12);
    private readonly HttpClient _httpClient;
    private readonly Func<AppSettings> _settingsProvider;
    private readonly Func<string?> _apiKeyProvider;
    private readonly IAppLogger _logger;
    private readonly TimeSpan _requestTimeout;

    public OpenAiTranslationService(
        HttpClient httpClient,
        Func<AppSettings> settingsProvider,
        Func<string?> apiKeyProvider,
        IAppLogger logger,
        TimeSpan? requestTimeout = null)
    {
        _httpClient = httpClient;
        _settingsProvider = settingsProvider;
        _apiKeyProvider = apiKeyProvider;
        _logger = logger;
        _requestTimeout = requestTimeout ?? RequestTimeout;
    }

    public Task TestConnectionAsync(CancellationToken cancellationToken) =>
        TranslateAsync("こんにちは", Array.Empty<TranslationExchange>(), cancellationToken);

    public async Task<string> TranslateAsync(
        string text,
        IReadOnlyList<TranslationExchange> context,
        CancellationToken cancellationToken,
        Func<bool>? retryAllowed = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("待翻译文本不能为空。", nameof(text));
        }

        var settings = _settingsProvider();
        var apiKey = _apiKeyProvider();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new TranslationServiceException("尚未设置 API Key。");
        }

        Exception? lastError = null;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stopwatch = Stopwatch.StartNew();
            try
            {
                using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutSource.CancelAfter(_requestTimeout);
                using var request = CreateRequest(settings, apiKey, text, context);
                using var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutSource.Token).ConfigureAwait(false);
                stopwatch.Stop();
                _logger.Info("translation_response", new Dictionary<string, object?>
                {
                    ["statusCode"] = (int)response.StatusCode,
                    ["durationMs"] = stopwatch.ElapsedMilliseconds,
                    ["attempt"] = attempt
                });

                if (response.IsSuccessStatusCode)
                {
                    return await ParseResponseAsync(response, timeoutSource.Token).ConfigureAwait(false);
                }

                var exception = new TranslationServiceException(
                    $"翻译接口返回 HTTP {(int)response.StatusCode}。",
                    response.StatusCode);
                if (!IsRetryable(response.StatusCode) || attempt == 2 || retryAllowed?.Invoke() == false)
                {
                    throw exception;
                }

                lastError = exception;
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                lastError = new TranslationServiceException("翻译请求超时（12 秒）。", null, exception);
                if (attempt == 2 || retryAllowed?.Invoke() == false)
                {
                    throw lastError;
                }
            }
            catch (HttpRequestException exception)
            {
                lastError = new TranslationServiceException("无法连接翻译接口。", exception.StatusCode, exception);
                if (attempt == 2 || retryAllowed?.Invoke() == false)
                {
                    throw lastError;
                }
            }
        }

        throw lastError ?? new TranslationServiceException("翻译失败。");
    }

    private static HttpRequestMessage CreateRequest(
        AppSettings settings,
        string apiKey,
        string text,
        IReadOnlyList<TranslationExchange> context)
    {
        var endpoint = settings.BaseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? settings.BaseUrl
            : settings.BaseUrl.TrimEnd('/') + "/chat/completions";
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = JsonContent.Create(new
        {
            model = settings.Model,
            temperature = 0,
            stream = false,
            messages = BuildMessages(text, context)
        });
        return request;
    }

    /// <summary>
    /// 上文以历史轮次的形式给出，而不是塞进 system 提示。
    /// 字幕是逐句切分的，模型需要前几句才能正确处理日语省略的主语和代词。
    /// </summary>
    private static object[] BuildMessages(string text, IReadOnlyList<TranslationExchange> context)
    {
        var messages = new List<object>(context.Count * 2 + 2)
        {
            new
            {
                role = "system",
                content = "将用户提供的日语字幕翻译为自然、简洁的简体中文。只返回译文，不解释，不添加引号。" +
                    "前面的轮次是同一段语音的上文，用于保持人称、术语和语气一致，不要重复翻译它们。"
            }
        };

        foreach (var exchange in context)
        {
            messages.Add(new { role = "user", content = exchange.SourceText });
            messages.Add(new { role = "assistant", content = exchange.TranslatedText });
        }

        messages.Add(new { role = "user", content = text });
        return messages.ToArray();
    }

    private static async Task<string> ParseResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("choices", out var choices) ||
            choices.GetArrayLength() == 0 ||
            !choices[0].TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var content))
        {
            throw new TranslationServiceException("翻译接口响应缺少 choices[0].message.content。");
        }

        var translatedText = content.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(translatedText))
        {
            throw new TranslationServiceException("翻译接口返回了空译文。");
        }

        return translatedText;
    }

    private static bool IsRetryable(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.TooManyRequests || (int)statusCode >= 500;
}
