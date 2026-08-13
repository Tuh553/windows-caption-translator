using System.Net;

namespace WindowsCaptionTranslator.Services;

public sealed class TranslationServiceException : Exception
{
    public TranslationServiceException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode? StatusCode { get; }
}
