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
    public async Task BurstBeforeResumedDeviceProgressRetainsEveryQuietSampleAndItsOrder()
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        await player.EnqueueAsync(new byte[7680]);
        output.PlayedSamples = 3840;
        clock.Advance(500);

        var frames = Enumerable.Range(0, 14).Select(_ => new byte[1732]).ToArray();
        frames[8][^2] = 1;
        foreach (var frame in frames)
            await player.EnqueueAsync(frame);

        Assert.Equal(new AudioPlaybackPosition(3840, 14 * 866, 0), player.Position());
        Assert.Equal(frames.SelectMany(bytes => bytes), output.Frames.Skip(1).SelectMany(bytes => bytes));
    }

    private static byte[] Dither()
    {
        var frame = new byte[1920];
        for (int i = 0; i < frame.Length; i += 6)
        {
            frame[i] = frame[i + 1] = 255; // -1, 0, +1
            frame[i + 4] = 1;
        }
        return frame;
    }

    private static void SimulateBurst(ContinuousVoicePlayback player, Output output, Clock clock,
        int gapMs = 750, int drained = 3840, int burst = 18)
    {
        player.Enqueue(new byte[7680]);
        output.PlayedSamples = drained;
        clock.Advance(gapMs);
        for (int i = 0; i < burst; i++) player.Enqueue(Dither());
    }

    [Fact]
    public async Task DitherAfterUnderrunReturnsToStartupDepthAndKeepsExactAccounting()
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        SimulateBurst(player, output, clock);
        for (int i = 0; i < 20; i++)
        {
            output.PlayedSamples += 960;
            clock.Advance(40);
            await player.EnqueueAsync(Dither());
            var current = player.Position();
            Assert.True(current.QueuedSamples >= 3600);
            Assert.Equal(3840 + (19 + i) * 960, current.PlayedSamples + current.QueuedSamples + current.DiscardedSamples);
        }
        Assert.Equal(new AudioPlaybackPosition(23040, 3840, 13440), player.Position());
        Assert.Equal(25, output.Frames.Count);
        Assert.All(output.Frames.Skip(1), frame => Assert.Equal(Dither(), frame));
        player.Clear();
        Assert.Equal(new AudioPlaybackPosition(23040, 0, 17280), player.Position());
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(417, -2)]
    [InlineData(959, 2)]
    [InlineData(959, -32768)]
    public void OneNonDitherSamplePreservesEntireFrameAndResetsQuietLeadIn(int index, int value)
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        SimulateBurst(player, output, clock);
        output.PlayedSamples += 960;
        var protectedFrame = Dither();
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(protectedFrame.AsSpan(index * 2), (short)value);
        player.Enqueue(protectedFrame);
        Assert.Equal(protectedFrame, output.Frames.Last());
        for (int i = 0; i < 4; i++) player.Enqueue(Dither());
        Assert.Equal(0, player.Position().DiscardedSamples);
        player.Enqueue(Dither());
        Assert.Equal(960, player.Position().DiscardedSamples);
    }

    [Theory]
    [InlineData(399, 3840, 18)] // no material input gap
    [InlineData(750, 3839, 18)] // device never drained
    [InlineData(750, 3840, 8)]  // no material catch-up burst
    public void DitherAloneCannotTriggerRecovery(int gap, int played, int burst)
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        SimulateBurst(player, output, clock, gap, played, burst);
        for (int i = 0; i < 30; i++)
        {
            output.PlayedSamples += 960;
            clock.Advance(40);
            player.Enqueue(Dither());
        }
        Assert.Equal(0, player.Position().DiscardedSamples);
    }

    [Fact]
    public void RecoveryNeverExceedsMeasuredGapMinusPlayedSamples()
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        SimulateBurst(player, output, clock, gapMs: 500);
        output.PlayedSamples += 960;
        for (int i = 0; i < 12; i++) player.Enqueue(Dither());
        // 500ms represented 12000 samples including 3840 actually played.
        Assert.Equal(8 * 960, player.Position().DiscardedSamples);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DitherCannotMaskDeviceStallAfterBurst(bool brieflyResumed)
    {
        var output = new Output();
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => output, clock);
        SimulateBurst(player, output, clock);
        if (brieflyResumed)
        {
            output.PlayedSamples += 960;
            player.Enqueue(Dither());
            clock.Advance(100);
        }
        for (int i = 0; i < (brieflyResumed ? 8 : 7); i++) player.Enqueue(Dither());
        await Assert.ThrowsAsync<VoicePlaybackOverflowException>(() => player.EnqueueAsync(Dither()).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(24000, player.Position().QueuedSamples);
        Assert.Equal(brieflyResumed ? 960 : 0, player.Position().DiscardedSamples);
    }

    [Fact]
    public void ClearFencesRecoveryAcrossInterruptions()
    {
        var first = new Output();
        var second = new Output();
        var outputs = new Queue<Output>([first, second]);
        var clock = new Clock();
        using var player = new ContinuousVoicePlayback(() => outputs.Dequeue(), clock);
        SimulateBurst(player, first, clock);
        first.PlayedSamples += 960;
        player.Enqueue(Dither());
        player.Clear();
        var discarded = player.Position().DiscardedSamples;
        player.Enqueue(new byte[34560]);
        second.PlayedSamples = 960;
        player.Enqueue(Dither());
        Assert.Equal(discarded, player.Position().DiscardedSamples);
        Assert.Equal(17280, player.Position().QueuedSamples);
    }

    [Fact]
    public async Task BriefDevicePositionLagWaitsForActualSpaceWithoutChangingPcm()
    {
        var output = new Output();
        using var player = new ContinuousVoicePlayback(() => output, new Clock());
        await player.EnqueueAsync(new byte[47534]);
        byte[] arriving = new byte[1920];
        arriving[0] = 127;
        var pending = player.EnqueueAsync(arriving);

        Assert.False(pending.IsCompleted);
        Assert.Equal(new AudioPlaybackPosition(0, 23767, 0), player.Position());
        Assert.Single(output.Frames);
        output.PlayedSamples = 4320;
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(2, output.Frames.Count);
        Assert.Equal(arriving, output.Frames[1]);
        Assert.Equal(new AudioPlaybackPosition(4320, 20407, 0), player.Position());
    }

    [Fact]
    public async Task StalledDeviceFailsWithOriginalLimitAndNoUnboundedWait()
    {
        var output = new Output();
        using var player = new ContinuousVoicePlayback(() => output, new Clock());
        await player.EnqueueAsync(new byte[48000]);
        await Assert.ThrowsAsync<VoicePlaybackOverflowException>(() => player.EnqueueAsync([1, 2]).WaitAsync(TimeSpan.FromSeconds(2)));

        Assert.Single(output.Frames);
        Assert.Equal(new AudioPlaybackPosition(0, 24000, 0), player.Position());
        var immediate = player.EnqueueAsync([3, 4]);
        Assert.True(immediate.IsFaulted);
        await Assert.ThrowsAsync<VoicePlaybackOverflowException>(() => immediate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClearOrEndWhileWaitingNeverReplaysThePendingFrame(bool dispose)
    {
        var output = new Output();
        using var player = new ContinuousVoicePlayback(() => output, new Clock());
        await player.EnqueueAsync(new byte[48000]);
        var pending = player.EnqueueAsync([1, 2]);
        if (dispose)
            player.Dispose();
        else
            player.Clear();

        await pending.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Single(output.Frames);
        Assert.Equal(1, output.Disposals);
        Assert.Equal(new AudioPlaybackPosition(0, 0, 24001), player.Position());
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
