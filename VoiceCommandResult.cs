namespace RelogioDesktop;

internal sealed class VoiceCommandResult
{
    public string? Feedback { get; init; }
    public string? QuestionForAi { get; init; }
    public bool Handled => !string.IsNullOrWhiteSpace(Feedback) || !string.IsNullOrWhiteSpace(QuestionForAi);
}
