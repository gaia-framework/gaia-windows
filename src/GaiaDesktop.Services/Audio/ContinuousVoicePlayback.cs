using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;

namespace GaiaDesktop.Services.Audio;
/// <summary>Bounded PCM24 playback consumed by the native Windows audio engine.</summary>
internal sealed class ContinuousVoicePlayback : IDisposable
{
    private const int MaximumSamples = 24000;
    private readonly object gate = new();
    private readonly ILoggerService? logger;
    private readonly Func<INativePcmOutput> createOutput;
    private readonly TimeProvider clock;
    private readonly bool useTimer;
    private INativePcmOutput? output;
    private Timer? timer;
    private long firstInput, lastInput;
    private long received, played, playedBeforeClear, discarded;
    private bool started, disposed;
    private Exception? failure;

    public ContinuousVoicePlayback(ILoggerService? logger = null) : this(() => new NativePcmOutput(), TimeProvider.System, true, logger)
    {
    }

    internal ContinuousVoicePlayback(
        Func<INativePcmOutput> createOutput,
        TimeProvider clock,
        bool useTimer = false,
        ILoggerService? logger = null)
    {
        this.createOutput = createOutput;
        this.clock = clock;
        this.useTimer = useTimer;
        this.logger = logger;
    }

    public void Enqueue(byte[] pcm)
    {
        if (pcm.Length == 0 || pcm.Length % 2 != 0)
            throw new ArgumentException("Audio requires complete PCM16 samples.", nameof(pcm));

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ThrowIfFailed();
            UpdatePlayed();

            if (received - played + pcm.Length / 2 > MaximumSamples)
                throw new VoicePlaybackOverflowException($"engine=XAudio2; receivedSamples={received}; playedSamples={played}; queuedSamples={received - played}");

            if (output == null)
            {
                output = createOutput();
                firstInput = clock.GetTimestamp();

                if (useTimer)
                    timer = new Timer(_ => Tick(), null, 20, 20);
            }

            // Count the admitted frame before submission so a partial native failure is accounted for at teardown.
            lastInput = clock.GetTimestamp();
            received += pcm.Length / 2;

            try
            {
                output.Enqueue(pcm);

                if (!started && received >= 3600)
                    Start();
            }
            catch (Exception error)
            {
                failure = error;
                Clear();
                throw;
            }
        }
    }

    internal void Tick()
    {
        lock (gate)
        {
            if (disposed || output == null || failure != null)
                return;

            try
            {
                if (!started && clock.GetElapsedTime(firstInput) >= TimeSpan.FromMilliseconds(150))
                    Start();
                else if (started && clock.GetElapsedTime(lastInput) >= TimeSpan.FromMilliseconds(40))
                    output.Flush();

                UpdatePlayed();
            }
            catch (Exception error)
            {
                failure = error;
                Clear();
            }
        }
    }

    private void Start()
    {
        output!.Start();
        started = true;
    }

    private void UpdatePlayed()
    {
        if (output == null)
            return;

        var current = output.PlayedSamples;

        if (current < played || current > received)
            throw new InvalidOperationException("Native voice output reported an invalid PCM position.");

        played = current;
    }

    private void ThrowIfFailed()
    {
        if (failure != null)
            throw new InvalidOperationException("Voice output device failed.", failure);
    }

    public AudioPlaybackPosition Position()
    {
        lock (gate)
        {
            ThrowIfFailed();
            UpdatePlayed();

            return new(playedBeforeClear + played, received - played, discarded);
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            timer?.Dispose();
            timer = null;

            try
            {
                UpdatePlayed();
            }
            catch (Exception error)
            {
                logger?.Warn("Voice output position unavailable at shutdown: " + error.GetType().Name);
            }

            playedBeforeClear += played;
            discarded += received - played;

            try
            {
                output?.Dispose();

                if (output != null)
                    logger?.Info($"Voice output stopped: engine=XAudio2; receivedSamples={received}; playedSamples={played}; queuedSamples={received - played}");
            }
            finally
            {
                output = null;
                received = played = 0;
                started = false;
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;

            disposed = true;
            Clear();
        }
    }
}
