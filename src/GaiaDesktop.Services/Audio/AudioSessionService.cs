using NAudio.Wave;
using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;

namespace GaiaDesktop.Services.Audio
{
    public sealed class AudioSessionService : IAudioSessionService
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

        private readonly System.Threading.Lock inputGate = new();
        private WaveInEvent? waveIn;
        private Action<Exception>? onCaptureFailure;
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
        private readonly object lockObj = new();
        // How many seconds to buffer before starting playback
        private readonly double initialBufferSeconds = 1.0;

        private double initialBufferThresholdBytes => floatOutputFormat.AverageBytesPerSecond * initialBufferSeconds;

        public Task StartRecordingAsync() => StartRecordingCoreAsync(null);

        Task IAudioSessionService.StartRecordingAsync(Action<Exception>? captureFailed) => StartRecordingCoreAsync(captureFailed);

        private Task StartRecordingCoreAsync(Action<Exception>? captureFailed)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (continuousVoice)
                return (communicationsCapture ?? throw new InvalidOperationException("Communications capture is unavailable on this platform.")).StartAsync();

            lock (inputGate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (waveIn == null)
                    StartInput();

                // A repeated configuration can reuse the same device. Only its latest owner
                // should hear about a failure on the recording worker.
                onCaptureFailure = captureFailed;
            }

            return Task.CompletedTask;
        }

        private void StartInput()
        {
            var input = new WaveInEvent
            {
                WaveFormat = inputFormat,
                BufferMilliseconds = 100
            };
            waveIn = input;
            input.DataAvailable += OnDataAvailable;
            input.RecordingStopped += OnRecordingStopped;

            try
            {
                input.StartRecording();
            }
            catch
            {
                // A failed open has no recording worker to raise RecordingStopped.
                ReleaseInput(input);
                throw;
            }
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
            if (sender is not WaveInEvent input)
                return;

            var report = ReleaseInput(input);
            if (e.Exception is { } failure)
                report?.Invoke(failure);
        }

        private Action<Exception>? ReleaseInput(WaveInEvent input)
        {
            lock (inputGate)
            {
                if (!ReferenceEquals(waveIn, input))
                    return null;

                var report = onCaptureFailure;
                onCaptureFailure = null;
                waveIn = null;
                input.DataAvailable -= OnDataAvailable;
                input.RecordingStopped -= OnRecordingStopped;
                input.Dispose();
                return report;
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

            lock (inputGate)
            {
                if (waveIn == null)
                    return;

                onCaptureFailure = null;
                waveIn.StopRecording();
            }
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
            }
        }

        public async Task PlayAudioFromBase64(string base64Data)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            // Step 1: Decode base64 to PCM16(24kHz)
            byte[] pcm24kHz = Convert.FromBase64String(base64Data);

            if (continuousVoice)
            {
                try
                {
                    await (continuousPlayback ?? throw new InvalidOperationException("Continuous playback is not initialized.")).EnqueueAsync(pcm24kHz).ConfigureAwait(false);
                }
                catch (VoicePlaybackOverflowException error)
                {
                    logger?.Error(error.ToString()); // Contains only queue/device timing, never audio or credentials.
                    throw;
                }

                return;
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
        }

        public async Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default)
        {
            StreamingWaveProvider source;
            lock (lockObj)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (continuousVoice || streamingWaveProvider == null || accumulatedBytes == 0)
                    throw new OperationCanceledException("No Realtime audio is queued.", cancellationToken);

                source = streamingWaveProvider;
                if (!startedPlayback)
                {
                    StartPlayback();
                    startedPlayback = true;
                }
            }

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                lock (lockObj)
                {
                    if (!ReferenceEquals(source, streamingWaveProvider) || waveOut?.PlaybackState != PlaybackState.Playing)
                        throw new OperationCanceledException("Playback stopped.", cancellationToken);

                    if (source.PlayedThrough(waveOut.GetPosition()))
                        return;
                }

                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }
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
            lock (inputGate)
            {
                if (disposed)
                    return;

                disposed = true;
                if (waveIn is { } input)
                    ReleaseInput(input);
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
