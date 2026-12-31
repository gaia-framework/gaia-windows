using System.Diagnostics;
using NAudio.Wave;

namespace GaiaDesktop.Services.Audio;
/// <summary>Bounded PCM queue with device-position accounting, excluding inserted silence.</summary>
public sealed class TrackedPcmWaveProvider : IWaveProvider
{
    private readonly System.Threading.Lock gate = new();
    private readonly Queue<byte[]> chunks = new();
    private readonly Queue<(long Start, long End)> renderedRanges = new();
    private readonly int maximumBytes;
    private readonly Func<long> timestamp;
    private readonly Queue<(long At, int Bytes)> arrivalWindow = new(64);
    private long lastEnqueueAt, insertedSilenceBytes, consecutiveSilenceBytes, longestSilenceBytes;
    private int arrivalWindowBytes, maximumArrivalWindowBytes;
    private double longestEnqueueGapMs;
    private int chunkOffset;
    private long queuedBytes;
    private long renderedBytes;
    private long playedBytes;
    private long receivedBytes;
    private long firstReadAt, lastReadAt, readCalls, stalledReads;
    private double longestReadGapMs, excessReadGapMs;
    private int lastReadBytes;
    private TimeSpan gcPauseAtStart;
    private readonly int[] gcCollectionsAtStart = new int[3];

    public WaveFormat WaveFormat { get; } = new(24000, 16, 1);

    public TrackedPcmWaveProvider(int maximumBytes = 48000) : this(maximumBytes, Stopwatch.GetTimestamp)
    {
    }

    internal TrackedPcmWaveProvider(int maximumBytes, Func<long> timestamp)
    {
        this.maximumBytes = maximumBytes;
        this.timestamp = timestamp;
    }

    public void Enqueue(byte[] pcm)
    {
        if (pcm.Length == 0 || pcm.Length % 2 != 0)
            throw new ArgumentException("Audio requires complete PCM16 samples.", nameof(pcm));

        lock (gate)
        {
            if (queuedBytes + pcm.Length > maximumBytes)
                throw Overflow();

            var now = timestamp();

            if (lastEnqueueAt != 0)
                longestEnqueueGapMs = Math.Max(longestEnqueueGapMs, Stopwatch.GetElapsedTime(lastEnqueueAt, now).TotalMilliseconds);

            lastEnqueueAt = now;

            while (arrivalWindow.TryPeek(out var arrival) && Stopwatch.GetElapsedTime(arrival.At, now).TotalMilliseconds >= 100)
            {
                arrivalWindow.Dequeue();
                arrivalWindowBytes -= arrival.Bytes;
            }

            // Timing history stays bounded even for unusually small PCM frames.
            if (arrivalWindow.Count == 64)
                arrivalWindowBytes -= arrivalWindow.Dequeue().Bytes;

            arrivalWindow.Enqueue((now, pcm.Length));
            arrivalWindowBytes += pcm.Length;
            maximumArrivalWindowBytes = Math.Max(maximumArrivalWindowBytes, arrivalWindowBytes);
            chunks.Enqueue(pcm);
            queuedBytes += pcm.Length;
            receivedBytes += pcm.Length;
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        lock (gate)
        {
            var now = timestamp();

            if (firstReadAt == 0)
            {
                firstReadAt = now;
                gcPauseAtStart = GC.GetTotalPauseDuration();

                for (var generation = 0; generation < 3; generation++)
                    gcCollectionsAtStart[generation] = GC.CollectionCount(generation);
            }

            if (lastReadAt != 0)
            {
                var gapMs = Stopwatch.GetElapsedTime(lastReadAt, now).TotalMilliseconds;
                var expectedMs = lastReadBytes / 48.0;
                longestReadGapMs = Math.Max(longestReadGapMs, gapMs);

                if (gapMs > expectedMs + 10)
                {
                    stalledReads++;
                    excessReadGapMs += gapMs - expectedMs;
                }
            }

            lastReadAt = now;
            lastReadBytes = count;
            readCalls++;

            var written = 0;

            while (written < count && chunks.TryPeek(out var pcm))
            {
                var length = Math.Min(count - written, pcm.Length - chunkOffset);
                Buffer.BlockCopy(pcm, chunkOffset, buffer, offset + written, length);
                chunkOffset += length;
                written += length;
                queuedBytes -= length;

                if (chunkOffset == pcm.Length)
                {
                    chunks.Dequeue();
                    chunkOffset = 0;
                }
            }

            if (written > 0)
                renderedRanges.Enqueue((renderedBytes, renderedBytes + written));

            var silence = count - written;
            insertedSilenceBytes += silence;
            consecutiveSilenceBytes = silence == count ? consecutiveSilenceBytes + silence : silence;
            longestSilenceBytes = Math.Max(longestSilenceBytes, consecutiveSilenceBytes);
            Array.Clear(buffer, offset + written, silence);
            renderedBytes += count;

            return count;
        }
    }

    private VoicePlaybackOverflowException Overflow() => new(TimingDiagnostic());

    internal string TimingDiagnostic()
    {
        lock (gate)
            return $"receivedBytes={receivedBytes}; queuedBytes={queuedBytes}; renderedBytes={renderedBytes}; readCalls={readCalls}; " + $"readSeconds={(firstReadAt == 0 ? 0 : Stopwatch.GetElapsedTime(firstReadAt).TotalSeconds):F3}; " + $"stalledReads={stalledReads}; longestReadGapMs={longestReadGapMs:F3}; excessReadGapMs={excessReadGapMs:F3}; " + $"gcPauseMs={(GC.GetTotalPauseDuration() - gcPauseAtStart).TotalMilliseconds:F3}; " + $"gcCollections={GC.CollectionCount(0) - gcCollectionsAtStart[0]}/{GC.CollectionCount(1) - gcCollectionsAtStart[1]}/{GC.CollectionCount(2) - gcCollectionsAtStart[2]}; " + $"gcLatency={System.Runtime.GCSettings.LatencyMode}; managedHeapBytes={GC.GetGCMemoryInfo().HeapSizeBytes}; " + $"longestEnqueueGapMs={longestEnqueueGapMs:F3}; maxEnqueue100msBytes={maximumArrivalWindowBytes}; " + $"insertedSilenceBytes={insertedSilenceBytes}; longestSilenceBytes={longestSilenceBytes}";
    }

    public (long Played, long Queued) Position(long deviceBytes)
    {
        lock (gate)
        {
            deviceBytes = Math.Clamp(deviceBytes, 0, renderedBytes);

            while (renderedRanges.TryPeek(out var range) && range.End <= deviceBytes)
            {
                playedBytes += range.End - range.Start;
                renderedRanges.Dequeue();
            }

            var partial = renderedRanges.TryPeek(out var pending) ? Math.Max(0, deviceBytes - pending.Start) : 0;
            var played = Math.Min(receivedBytes, playedBytes + partial);

            return (played / 2, (receivedBytes - played) / 2);
        }
    }
}

internal sealed class VoicePlaybackOverflowException(string diagnostic) : InvalidOperationException(
    "Voice playback fell behind. Check your audio device and connection, then start a new call.")
{
    public override string ToString() => base.ToString() + "\nPlayback timing: limitMs=1000; " + diagnostic;
}
