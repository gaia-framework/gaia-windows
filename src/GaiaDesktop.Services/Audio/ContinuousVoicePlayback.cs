using System.Buffers.Binary;
using GaiaDesktop.Shared.Services.Audio;
using Gaia.Sdk.Contracts.Services.Common;

namespace GaiaDesktop.Services.Audio;
/// <summary>Bounded PCM24 playback consumed by the native Windows audio engine.</summary>
internal sealed class ContinuousVoicePlayback : IDisposable
{
    private const int MaximumSamples = 24000;
    private const int StartupSamples = 3600;
    private const int PressureBudgetMs = 100;
    private const int PollMs = 10;
    private readonly object gate = new();
    private readonly ILoggerService? logger;
    private readonly Func<INativePcmOutput> createOutput;
    private readonly TimeProvider clock;
    private readonly bool useTimer;
    private INativePcmOutput? output;
    private Timer? timer;
    private long firstInput, lastInput;
    private long received, played, playedBeforeClear, discarded;
    private long generation;
    private int waitingSamples, remainingWaitMs = PressureBudgetMs;
    private UnderrunRecovery recovery;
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

    // Only the single transport reader may wait for device progress. No second PCM queue:
    // a later frame cannot pass this one. Clear invalidates the wait on mute, interruption or end.
    public async Task EnqueueAsync(byte[] pcm)
    {
        long current;
        lock (gate)
        {
            if (waitingSamples != 0)
                throw Overflow();

            if (TryEnqueue(pcm)) return;

            if (!started || pcm.Length / 2 > MaximumSamples || remainingWaitMs <= 0)
                throw Overflow();

            current = generation;
            waitingSamples = pcm.Length / 2;
        }

        try
        {
            while (true)
            {
                var before = clock.GetTimestamp();
                await Task.Delay(PollMs).ConfigureAwait(false);
                lock (gate)
                {
                    if (current != generation) return;

                    remainingWaitMs -= Math.Max(PollMs, (int)Math.Ceiling(clock.GetElapsedTime(before).TotalMilliseconds));
                    if (TryEnqueue(pcm)) return;

                    if (remainingWaitMs <= 0) throw Overflow();
                }
            }
        }
        catch
        {
            lock (gate)
            {
                if (current == generation)
                    waitingSamples = 0;
            }

            throw;
        }
    }

    private VoicePlaybackOverflowException Overflow() =>
        new($"engine=XAudio2; receivedSamples={received}; playedSamples={played}; queuedSamples={received - played}");

    public void Enqueue(byte[] pcm)
    {
        lock (gate)
        {
            if (waitingSamples != 0 || !TryEnqueue(pcm))
                throw Overflow();
        }
    }

    private bool TryEnqueue(byte[] pcm)
    {
        if (pcm.Length == 0 || pcm.Length % 2 != 0)
            throw new ArgumentException("Audio requires complete PCM16 samples.", nameof(pcm));

        ObjectDisposedException.ThrowIf(disposed, this);
        ThrowIfFailed();
        UpdatePlayed();

        var samples = pcm.Length / 2;
        if (samples > MaximumSamples)
            return false;

        // A full queue may be polled more than once for this same frame. Commit
        // timing, device progress and silence only when we accept it.
        var next = recovery;
        var now = clock.GetTimestamp();
        if (started && next.CanSkipDither(clock, lastInput, now, received, played, pcm))
        {
            recovery = next;
            lastInput = now;
            discarded += samples;
            waitingSamples = 0;
            return true;
        }

        if (received - played + samples > MaximumSamples)
            return false;

        recovery = next;

        // Re-arm only after returning below the normal half-second playback target.
        if (received - played + samples <= MaximumSamples / 2)
            remainingWaitMs = PressureBudgetMs;

        if (output == null)
        {
            output = createOutput();
            firstInput = clock.GetTimestamp();

            if (useTimer)
                timer = new Timer(_ => Tick(), null, 20, 20);
        }

        // Count the admitted frame before submission so a partial native failure is accounted for at teardown.
        lastInput = clock.GetTimestamp();
        received += samples;
        waitingSamples = 0;

        try
        {
            output.Enqueue(pcm);

            if (!started && received >= StartupSamples)
                Start();

            return true;
        }
        catch (Exception error)
        {
            failure = error;
            Clear();
            throw;
        }
    }

    // XAudio2 plays at the device clock. If the network drains the device and
    // then delivers a burst, a real-time stream retains that extra latency.
    // Recover only from the measured gap, never by resampling or clipping voice.
    private struct UnderrunRecovery
    {
        private const int GapMs = 400;
        private const int BurstSamples = GapMs * MaximumSamples / 1000;
        private long lastPlayed, drainedAt, remaining, lastProgress;
        private int ditherSamples;
        private bool burst, resumed;

        public bool CanSkipDither(TimeProvider clock, long lastInput, long now, long received, long played, ReadOnlySpan<byte> pcm)
        {
            var delta = played - lastPlayed;
            lastPlayed = played;
            var queued = received - played;
            var elapsed = clock.GetElapsedTime(lastInput, now).TotalMilliseconds;
            if (elapsed >= GapMs)
            {
                // Only arm after a real drain. A stopped device must still hit
                // the hard limit, even if a sender keeps delivering silence.
                this = new UnderrunRecovery { lastPlayed = played, drainedAt = received };
                if (queued == 0 && delta > 0)
                    remaining = Math.Clamp((long)(elapsed * MaximumSamples / 1000) - delta, 0, MaximumSamples);
            }

            if (remaining == 0)
                return false;

            if (delta > 0 && played > drainedAt)
            {
                resumed = true;
                lastProgress = now;
            }

            burst |= queued >= BurstSamples;
            if (burst ? queued < StartupSamples : received - drainedAt >= MaximumSamples)
            {
                remaining = 0;
                return false;
            }

            // Idle PCM16 may be dithered. A single sample outside {-1, 0, 1}
            // preserves the entire frame and restarts the quiet lead-in.
            if (!IsDither(pcm))
            {
                ditherSamples = 0;
                return false;
            }

            var samples = pcm.Length / 2;
            var sustained = ditherSamples >= StartupSamples;
            ditherSamples = Math.Min(StartupSamples, ditherSamples + samples);
            if (!burst || !resumed || !sustained || samples > StartupSamples || samples > remaining ||
                clock.GetElapsedTime(lastProgress, now).TotalMilliseconds >= PressureBudgetMs)
                return false;

            remaining -= samples;
            return true;
        }

        private static bool IsDither(ReadOnlySpan<byte> pcm)
        {
            for (var i = 0; i < pcm.Length; i += 2)
            {
                if (BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]) is < -1 or > 1)
                    return false;
            }

            return true;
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
            generation++;
            recovery = default;
            discarded += received - played + waitingSamples;
            waitingSamples = 0;
            remainingWaitMs = PressureBudgetMs;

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
