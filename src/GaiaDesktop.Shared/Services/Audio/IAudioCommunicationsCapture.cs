namespace GaiaDesktop.Shared.Services.Audio;
/// <summary>Platform communications capture with locally enforced mute and PCM24 output.</summary>
public interface IAudioCommunicationsCapture : IDisposable
{
    event Action<byte[]>? AudioCaptured;

    event Action<Exception>? Failed;

    Task StartAsync();

    void SetMuted(bool muted);

    void Stop();
}
