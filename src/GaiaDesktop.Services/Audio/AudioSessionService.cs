using NAudio.Wave;
using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;

namespace GaiaDesktop.Services.Audio
{
    public class AudioSessionService : IAudioSessionService
    {
        public event Action<byte[]>? AudioChunkCaptured;

        public event Action<Exception>? AudioFailed;

        private readonly IAudioCommunicationsCapture? communicationsCapture;
        private readonly ILoggerService? logger;

        public AudioSessionService(IAudioCommunicationsCapture? communicationsCapture = null, ILoggerService? logger = null)
        {
            this.logger = logger;
            this.communicationsCapture = communicationsCapture;

            if (communicationsCapture != null)
            {
                communicationsCapture.AudioCaptured += pcm =>
                {
                    if (microphoneMuted)
                        Array.Clear(pcm);

                    AudioChunkCaptured?.Invoke(pcm);
                };
                communicationsCapture.Failed += error => AudioFailed?.Invoke(error);
            }
        }

        private WaveInEvent? waveIn;
        private WaveOutEvent? waveOut;
        // Input: PCM16(24kHz, mono)
        private readonly WaveFormat inputFormat = new WaveFormat(24000, 16, 1);
        // Intermediate after resample: PCM16(48kHz, mono)
        private readonly WaveFormat intermediateFormat = new WaveFormat(48000, 16, 1);
        // Final playback format: float32(48kHz, mono)
        private readonly WaveFormat floatOutputFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 1);
        private StreamingWaveProvider? streamingWaveProvider;
        private bool startedPlayback;
        private bool disposed;
        private bool continuousVoice;
        private volatile bool microphoneMuted;
        private ContinuousVoicePlayback? continuousPlayback;
        private double accumulatedBytes; // track how many bytes accumulated before starting playback
        private DateTimeOffset? estimatedPlaybackCompleteAtUtc;
        private readonly object lockObj = new();
        // How many seconds to buffer before starting playback
        private double initialBufferSeconds = 1.0;

        private double initialBufferThresholdBytes => floatOutputFormat.AverageBytesPerSecond * initialBufferSeconds;

        public Task StartRecordingAsync()
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (continuousVoice)
                return (communicationsCapture ?? throw new InvalidOperationException("Communications capture is unavailable on this platform.")).StartAsync();

            if (waveIn != null)
                return Task.CompletedTask;

            waveIn = new WaveInEvent
            {
                WaveFormat = inputFormat,
                BufferMilliseconds = continuousVoice ? 40 : 100
            };
            waveIn.DataAvailable += OnDataAvailable;
            waveIn.RecordingStopped += OnRecordingStopped;
            waveIn.StartRecording();

            return Task.CompletedTask;
        }

        private void OnDataAvailable(object? sender, WaveInEventArgs e)
        {
            byte[] pcmData = new byte[e.BytesRecorded];
            Array.Copy(e.Buffer, pcmData, e.BytesRecorded);

            if (microphoneMuted)
                Array.Clear(pcmData);

            AudioChunkCaptured?.Invoke(pcmData);
        }

        private void OnRecordingStopped(object? sender, StoppedEventArgs e)
        {
            // Dispose WaveIn here safely after it has fully stopped
            if (waveIn != null)
            {
                waveIn.DataAvailable -= OnDataAvailable;
                waveIn.RecordingStopped -= OnRecordingStopped;
                waveIn.Dispose();
                waveIn = null;
            }
        }

        public void StopRecording()
        {
            if (continuousVoice)
            {
                communicationsCapture?.Stop();
                ClearPlayer();

                return;
            }

            if (waveIn == null)
                return;

            // Stop capturing audio
            waveIn.StopRecording();
            // Also stop playback and clear pending data so that audio stops playing
            ClearPlayer();
        }

        public void ClearPlayer()
        {
            continuousPlayback?.Clear();
            lock (lockObj)
            {
                waveOut?.Stop();
                waveOut?.Dispose();
                waveOut = null;
                streamingWaveProvider?.Clear();
                streamingWaveProvider = null;
                startedPlayback = false;
                accumulatedBytes = 0;
                estimatedPlaybackCompleteAtUtc = null;
            }
        }

        public Task PlayAudioFromBase64(string base64Data)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            // Step 1: Decode base64 to PCM16(24kHz)
            byte[] pcm24kHz = Convert.FromBase64String(base64Data);

            if (continuousVoice)
            {
                try
                {
                    (continuousPlayback ?? throw new InvalidOperationException("Continuous playback is not initialized.")).Enqueue(pcm24kHz);
                }
                catch (VoicePlaybackOverflowException error)
                {
                    logger?.Error(error.ToString()); // Contains only queue/device timing, never audio or credentials.
                    throw;
                }

                return Task.CompletedTask;
            }

            // Step 2: Resample PCM16(24kHz) to PCM16(48kHz)
            byte[] pcm48kHz = ResamplePCM16(pcm24kHz, inputFormat, intermediateFormat);
            // Step 3: Convert PCM16(48kHz) → float32(48kHz)
            float[] float48kHz = PCM16ToFloat32(pcm48kHz);
            // Step 4: Convert float32 array to byte[] in IEEE float format
            byte[] floatBytes = Float32ToBytes(float48kHz);
            lock (lockObj)
            {
                if (streamingWaveProvider == null)
                {
                    streamingWaveProvider = new StreamingWaveProvider(floatOutputFormat);
                }

                // Enqueue the converted audio data
                streamingWaveProvider.Enqueue(floatBytes);
                TrackEstimatedPlaybackCompletion(floatBytes.Length);

                // If we haven't started playback yet, accumulate until threshold
                if (!startedPlayback)
                {
                    accumulatedBytes += floatBytes.Length;

                    if (accumulatedBytes >= initialBufferThresholdBytes)
                    {
                        StartPlayback();
                        startedPlayback = true;
                    }
                }
            }

            return Task.CompletedTask;
        }

        public async Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default)
        {
            if (continuousVoice)
                return;

            TimeSpan remaining;
            lock (lockObj)
            {
                if (streamingWaveProvider != null && !startedPlayback && accumulatedBytes > 0)
                {
                    StartPlayback();
                    startedPlayback = true;
                }

                if (!estimatedPlaybackCompleteAtUtc.HasValue)
                {
                    return;
                }

                remaining = estimatedPlaybackCompleteAtUtc.Value - DateTimeOffset.UtcNow;
            }

            if (remaining <= TimeSpan.Zero)
            {
                return;
            }

            await Task.Delay(remaining + TimeSpan.FromMilliseconds(250), cancellationToken);
        }

        private void TrackEstimatedPlaybackCompletion(int byteCount)
        {
            var duration = TimeSpan.FromSeconds(byteCount / (double)floatOutputFormat.AverageBytesPerSecond);
            var now = DateTimeOffset.UtcNow;
            var baseline = estimatedPlaybackCompleteAtUtc.HasValue && estimatedPlaybackCompleteAtUtc.Value > now ? estimatedPlaybackCompleteAtUtc.Value : now;
            estimatedPlaybackCompleteAtUtc = baseline + duration;
        }

        private void StartPlayback()
        {
            waveOut = new WaveOutEvent();
            waveOut.Init(streamingWaveProvider ?? throw new InvalidOperationException("The streaming provider must be initialized before playback starts."));
            waveOut.Play();
        }

        private static byte[] ResamplePCM16(byte[] inputPCM, WaveFormat inFormat, WaveFormat outFormat)
        {
            using var msIn = new MemoryStream(inputPCM);
            using var rawIn = new RawSourceWaveStream(msIn, inFormat);
            using var resampler = new MediaFoundationResampler(rawIn, outFormat)
            {
                ResamplerQuality = 60
            };

            return ReadFully(resampler);
        }

        private static float[] PCM16ToFloat32(byte[] pcmBytes)
        {
            int sampleCount = pcmBytes.Length / 2;
            float[] floatData = new float[sampleCount];

            for (int i = 0; i < sampleCount; i++)
            {
                short sample = (short)(pcmBytes[i * 2] | (pcmBytes[i * 2 + 1] << 8));
                floatData[i] = sample / 32768f;
            }

            return floatData;
        }

        private static byte[] Float32ToBytes(float[] floatData)
        {
            byte[] bytes = new byte[floatData.Length * 4];
            Buffer.BlockCopy(floatData, 0, bytes, 0, bytes.Length);

            return bytes;
        }

        private static byte[] ReadFully(MediaFoundationResampler waveProvider)
        {
            using var ms = new MemoryStream();
            var buffer = new byte[4096];
            int read;

            while ((read = waveProvider.Read(buffer, 0, buffer.Length)) > 0)
            {
                ms.Write(buffer, 0, read);
            }

            return ms.ToArray();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;

            if (waveIn != null)
            {
                waveIn.DataAvailable -= OnDataAvailable;
                waveIn.RecordingStopped -= OnRecordingStopped;
                waveIn.Dispose();
                waveIn = null;
            }

            ClearPlayer();
            continuousPlayback?.Dispose();
            communicationsCapture?.Dispose();
            GC.SuppressFinalize(this);
        }

        public void ConfigureContinuousVoice(bool enabled)
        {
            if (waveIn != null)
                throw new InvalidOperationException("Configure voice before starting capture.");

            ClearPlayer();
            continuousPlayback?.Dispose();
            continuousPlayback = enabled ? new ContinuousVoicePlayback(logger) : null;
            continuousVoice = enabled;
            microphoneMuted = false;
            communicationsCapture?.SetMuted(false);
        }

        public void SetMicrophoneMuted(bool muted)
        {
            microphoneMuted = muted;
            communicationsCapture?.SetMuted(muted);
        }

        public AudioPlaybackPosition GetPlaybackPosition() => continuousPlayback?.Position() ?? new(0, 0, 0);
    }
}
