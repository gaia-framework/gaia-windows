namespace GaiaDesktop.Shared.Services.Voice;
/// <summary>One microphone conversation across inline, standalone and background voice views.</summary>
public interface IVoiceCallCoordinator
{
    bool IsActive { get; }

    void StartInsightOffer(string conversationId, string sessionId, Audio.IAudioSessionService audio, CancellationToken token)
    {
    }

    void StartInsightOffer(string conversationId, string sessionId, Audio.IAudioSessionService audio,
        Action<InsightBriefingRequest?> display, CancellationToken token) =>
        StartInsightOffer(conversationId, sessionId, audio, token);

    void CancelInsightOffer()
    {
    }

    void NotifyClipUpdated(string sessionId, string entryId)
    {
    }

    Task WaitForClipUpdateAsync(string sessionId, string entryId, CancellationToken cancellationToken) => Task.Delay(750, cancellationToken);

    bool TryAcquireReplay(object nextOwner, Action stopNext) => !IsActive;

    void ReleaseReplay(object currentOwner)
    {
    }

    Task AcquireAsync(object nextOwner, Func<Task> stopNext, CancellationToken cancellationToken);

    void Release(object currentOwner);
}
