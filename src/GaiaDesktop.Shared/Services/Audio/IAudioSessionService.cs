using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Audio
{
    public interface IAudioSessionService : IDisposable
    {
        event Action<byte[]>? AudioChunkCaptured;

        event Action<Exception>? AudioFailed
        {
            add
            {
                // Audio implementations without a failure channel do not retain listeners.
            }

            remove
            {
                // The default accessor stores no handlers.
            }
        }

        Task StartRecordingAsync();

        // Optional late failure reporting for the standalone Realtime microphone.
        // Live calls use the independent AudioFailed event.
        Task StartRecordingAsync(Action<Exception>? captureFailed) => StartRecordingAsync();

        void StopRecording();

        void ClearPlayer();

        Task PlayAudioFromBase64(string base64Data);

        Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default);

        void ConfigureContinuousVoice(bool enabled)
        {
        }

        void SetMicrophoneMuted(bool muted)
        {
        }

        AudioPlaybackPosition GetPlaybackPosition() => new(0, 0, 0);
    }

    public readonly record struct AudioPlaybackPosition(long PlayedSamples, long QueuedSamples, long DiscardedSamples);
}
