namespace GaiaDesktop.Shared.Services.Audio;

public sealed record AudioReplayContext(
    string AttemptId,
    string SessionId,
    string EntryId,
    int Revision,
    string MediaId,
    string DownloadedSha256,
    int ByteCount,
    string ClipStatus);
public sealed record AudioPlaybackReceipt(AudioReplayContext Replay, long Generation, string Outcome);
/// <summary>One attempt can report one terminal observation; diagnostics never control playback.</summary>
public sealed class AudioPlaybackReceiptObservation(
    AudioReplayContext? context,
    long generation,
    object owner,
    Action<AudioPlaybackReceipt>? observer)
{
    private int reported;

    public void Report(object callbackOwner, string outcome)
    {
        if (!ReferenceEquals(owner, callbackOwner) || context == null || Interlocked.Exchange(ref reported, 1) != 0)
            return;

        try
        {
            observer?.Invoke(new(context, generation, outcome));
        }
        catch
        {
            // Optional diagnostics must not alter completion, failure or cancellation.
        }
    }
}
