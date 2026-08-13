namespace WindowsCaptionTranslator.Abstractions;

internal interface ILiveCaptionProcessGateway
{
    bool IsRunning();

    void Start();

    Task CloseAsync(CancellationToken cancellationToken);
}
