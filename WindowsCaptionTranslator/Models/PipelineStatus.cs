namespace WindowsCaptionTranslator.Models;

public enum PipelineState
{
    Idle,
    WaitingForStableText,
    Translating,
    Paused,
    Error
}

public sealed record PipelineStatus(PipelineState State, string Message);
