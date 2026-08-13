namespace WindowsCaptionTranslator.Models;

public enum CaptionSourceState
{
    Stopped,
    WaitingForWindow,
    Connected,
    Incompatible,
    Error
}

public sealed record CaptionSourceStatus(CaptionSourceState State, string Message);
