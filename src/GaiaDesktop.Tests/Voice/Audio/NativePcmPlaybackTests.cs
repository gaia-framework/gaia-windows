using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.Services.Audio;
using Xunit;

namespace GaiaDesktop.Tests;

public sealed class NativePcmPlaybackTests
{
    private sealed class Clock : TimeProvider
    {
        public long Ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Ticks;

        public void Advance(int ms) => Ticks += TimeSpan.FromMilliseconds(ms).Ticks;
    }

    private sealed class Output : INativePcmOutput
    {
        public long PlayedSamples { get; set; }

        public List<byte[]> Frames { get; } = [];

        public int Starts, Flushes, Disposals;
        public bool FailStart, FailFlush;

        public void Enqueue(ReadOnlySpan<byte> pcm) => Frames.Add(pcm.ToArray());

        public void Flush()
        {
            Flushes++;

            if (FailFlush)
                throw new IOException("native failure");
        }

        public void Start()
        {
            Starts++;

            if (FailStart)
                throw new IOException("native failure");
        }

        public void Dispose() => Disposals++;
    }

    [Fact]
    public void ShortReplyStartsAtBoundedDeadlineWithoutAnotherFrame()
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        player.Enqueue([1, 2]);
        clock.Advance(149);
        player.Tick();

        Assert.Equal(0, output.Starts);
        clock.Advance(1);
        player.Tick();

        Assert.Equal(1, output.Starts);
        clock.Advance(100);
        player.Tick();

        Assert.Equal(1, output.Starts);
        Assert.Equal(1, output.Flushes);
        Assert.Equal(new byte[] { 1, 2 }, output.Frames.Single());
        Assert.Equal(new AudioPlaybackPosition(0, 1, 0), player.Position());
    }

    [Fact]
    public void FullStartupBufferStartsImmediatelyAndCountsActualPcm()
    {
        var output = new Output();
        using var player = new ContinuousVoicePlayback(() => output, new Clock());
        player.Enqueue(new byte[7200]);

        Assert.Equal(1, output.Starts);
        output.PlayedSamples = 1200;

        Assert.Equal(new AudioPlaybackPosition(1200, 2400, 0), player.Position());
    }

    [Fact]
    public void NativeProgressAllowsNewAudioWithoutAnyManagedRenderOrTimerTick()
    {
        var output = new Output();
        using var player = new ContinuousVoicePlayback(() => output, new Clock());
        player.Enqueue(new byte[48000]);
        output.PlayedSamples = 20000;
        player.Enqueue(new byte[8000]);

        Assert.Equal(new AudioPlaybackPosition(20000, 8000, 0), player.Position());
        Assert.Equal(0, output.Flushes);
    }

    [Fact]
    public void OneSecondLimitStillRejectsOverloadWithoutAdmittingOrDroppingFrame()
    {
        var output = new Output();
        using var player = new ContinuousVoicePlayback(() => output, new Clock());
        player.Enqueue(new byte[48000]);

        Assert.Throws<VoicePlaybackOverflowException>(() => player.Enqueue([1, 2]));
        Assert.Single(output.Frames);
        Assert.Equal(new AudioPlaybackPosition(0, 24000, 0), player.Position());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void InvalidPcmNeverCreatesOutput(int bytes)
    {
        var creations = 0;
        using var player = new ContinuousVoicePlayback(() =>
        {
            creations++;

            return new Output();
        }, new Clock());

        Assert.Throws<ArgumentException>(() => player.Enqueue(new byte[bytes]));
        Assert.Equal(0, creations);
    }

    [Fact]
    public void ClearStopsOwnedOutputAndAccountsDiscardedAudioAcrossRepeatedOutput()
    {
        var first = new Output();
        var second = new Output();
        var outputs = new Queue<Output>([first, second]);
        using var player = new ContinuousVoicePlayback(() => outputs.Dequeue(), new Clock());
        player.Enqueue(new byte[20]);
        first.PlayedSamples = 3;
        player.Clear();

        Assert.Equal(1, first.Disposals);
        player.Enqueue(new byte[10]);
        second.PlayedSamples = 2;

        Assert.Equal(new AudioPlaybackPosition(5, 3, 7), player.Position());
        player.Clear();

        Assert.Equal(1, second.Disposals);
        Assert.Equal(new AudioPlaybackPosition(5, 0, 10), player.Position());
    }

    [Fact]
    public void StartFailureDisposesOutputAndDoesNotAutomaticallyRetry()
    {
        var output = new Output
        {
            FailStart = true
        };
        var creations = 0;
        using var player = new ContinuousVoicePlayback(() =>
        {
            creations++;

            return output;
        }, new Clock());

        Assert.Throws<IOException>(() => player.Enqueue(new byte[7200]));
        Assert.Equal(1, output.Disposals);
        player.Tick();

        Assert.Throws<InvalidOperationException>(() => player.Enqueue([1, 2]));
        Assert.Equal(1, creations);
    }

    [Fact]
    public void FlushFailureStopsPlaybackAndRetainsFailure()
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        player.Enqueue([1, 2]);
        clock.Advance(150);
        player.Tick();
        output.FailFlush = true;
        player.Tick();

        Assert.Equal(1, output.Disposals);
        Assert.Throws<InvalidOperationException>(() => player.Position());
        player.Tick();

        Assert.Equal(1, output.Disposals);
    }

    [Fact]
    public void DisposeIsIdempotentAndFencesLateTimerOrAudio()
    {
        var output = new Output();
        var player = new ContinuousVoicePlayback(() => output, new Clock());
        player.Enqueue([1, 2]);
        player.Dispose();
        player.Dispose();
        player.Tick();

        Assert.Equal(1, output.Disposals);
        Assert.Throws<ObjectDisposedException>(() => player.Enqueue([1, 2]));
    }

    [Fact]
    public void NativePositionMustBeMonotonicAndCannotInventPlayedSamples()
    {
        var output = new Output();
        using var player = new ContinuousVoicePlayback(() => output, new Clock());
        player.Enqueue(new byte[10]);
        output.PlayedSamples = 3;
        _ = player.Position();
        output.PlayedSamples = 2;

        Assert.Throws<InvalidOperationException>(() => player.Position());
        output.PlayedSamples = 6;

        Assert.Throws<InvalidOperationException>(() => player.Position());
        output.PlayedSamples = 3;
    }

    [Fact]
    public void StreamingTailOnlyFlushesAfterAnInputGap()
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        player.Enqueue(new byte[7200]);
        clock.Advance(20);
        player.Tick();

        Assert.Equal(0, output.Flushes);
        player.Enqueue(new byte[2]);
        clock.Advance(39);
        player.Tick();

        Assert.Equal(0, output.Flushes);
        clock.Advance(1);
        player.Tick();

        Assert.Equal(1, output.Flushes);
    }

    [Fact]
    public void TinyFramesCoalesceWithinNativeBufferCountWhileRetainingEveryByte()
    {
        var frames = new List<byte[]>();
        var pending = new PcmSubmissionBuffer(pcm => frames.Add(pcm.ToArray()));
        var expected = new byte[48000];

        for (var i = 0; i < expected.Length; i++)
            expected[i] = (byte)i;

        for (var i = 0; i < expected.Length; i += 2)
            pending.Enqueue(expected.AsSpan(i, 2));

        pending.Flush();

        Assert.Equal(50, frames.Count);
        Assert.Equal(expected, frames.SelectMany(frame => frame).ToArray());
    }

    [Fact]
    public void PartialFinalFrameFlushesExactlyOnceAndPreservesOrder()
    {
        var frames = new List<byte[]>();
        var pending = new PcmSubmissionBuffer(pcm => frames.Add(pcm.ToArray()));
        var expected = Enumerable.Range(0, 1300).Select(i => (byte)i).ToArray();
        pending.Enqueue(expected.AsSpan(0, 866));
        pending.Enqueue(expected.AsSpan(866));
        pending.Flush();
        pending.Flush();

        Assert.Equal(2, frames.Count);
        Assert.Equal(960, frames[0].Length);
        Assert.Equal(340, frames[1].Length);
        Assert.Equal(expected, frames.SelectMany(frame => frame).ToArray());
    }
}
