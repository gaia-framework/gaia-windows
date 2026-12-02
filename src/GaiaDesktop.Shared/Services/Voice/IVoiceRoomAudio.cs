using Gaia.Sdk.Contracts.Dto.Voice;

namespace GaiaDesktop.Shared.Services.Voice;
/// <summary>Call-owned RTC audio. SDK and browser types stay in the platform implementation.</summary>
public interface IVoiceRoomAudio : IDisposable
{
    event Action<bool>? ConnectionChanged;

    event Action<Exception>? Failed;

    Task ConnectAsync(VoiceMediaGrantDto grant, CancellationToken cancellationToken);

    void SetControls(bool active, bool microphoneMuted, bool outputMuted);

    VoiceRtcPlaybackReport? Playback { get; }
}

public interface IVoiceRoomAudioFactory
{
    IVoiceRoomAudio Create();
}
