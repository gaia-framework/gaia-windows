using Gaia.Sdk.Voice;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Voice;
using System.Security.Cryptography;

namespace GaiaDesktop.Services.Voice;
/// <summary>Replay resolves a finalized message revision; ordinary speech synthesis is never a fallback.</summary>
public sealed class VoiceMessageReplayService(IVoiceClient voice, IAudioMediaPlayerService player, IVoiceCallCoordinator calls)
{
    public async Task PlayAsync(
        string sessionId,
        string entryId,
        Action<string> notice,
        Action started,
        CancellationToken cancellationToken)
    {
        using var playback = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var owner = new object();

        if (!calls.TryAcquireReplay(owner, () =>
        {
            playback.Cancel();
            player.Stop();
        }))
        {
            notice("End the active voice call before replaying saved audio.");

            return;
        }

        try
        {
            using var preparation = CancellationTokenSource.CreateLinkedTokenSource(playback.Token);
            preparation.CancelAfter(TimeSpan.FromSeconds(30));

            var clip = await WaitForClipAsync(sessionId, entryId, notice, preparation.Token);
            if (clip == null)
                return;

            if (clip.Status is not ("available" or "partial") || clip.Media == null)
            {
                notice(clip.Status == "disabled" ? "Message recording is disabled." : "This message recording is unavailable.");

                return;
            }

            notice(clip.Status == "partial" ? "Original audio · Partial coverage" : "Original audio");

            var bytes = await voice.DownloadEntryReplayAsync(clip, preparation.Token);
            using var content = new MemoryStream(bytes, writable: false);
            var context = new AudioReplayContext(Guid.NewGuid().ToString("D"), sessionId, entryId, clip.Revision, clip.MediaId ?? clip.Media.MediaId, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length, clip.Status);
            playback.Token.ThrowIfCancellationRequested();
            started();
            await player.PlayAudioAsync(content, "audio/wav", context, playback.Token);
        }
        finally
        {
            calls.ReleaseReplay(owner);
        }
    }

    private async Task<VoiceEntryReplayDto?> WaitForClipAsync(
        string sessionId, string entryId, Action<string> notice, CancellationToken token)
    {
        var revision = -1;

        while (true)
        {
            var clip = await voice.GetEntryReplayAsync(sessionId, entryId, token);

            if (clip.SessionId != sessionId || clip.EntryId != entryId)
                throw new InvalidDataException("Recording does not belong to this message.");

            if (clip.Scope == "session")
            {
                notice("No separate recording is available for this message. Open call recordings to listen to the call.");

                return null;
            }

            if (clip.Scope != "message" || clip.Revision < 0 || clip.Revision < revision)
                throw new InvalidDataException("Recording revision changed unexpectedly.");

            revision = clip.Revision;

            if (clip.Status != "preparing")
                return clip;

            notice("Preparing message audio…");
            await calls.WaitForClipUpdateAsync(sessionId, entryId, token);
        }
    }
}
