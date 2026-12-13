using GaiaDesktop.Services.Audio;
using Xunit;

namespace GaiaDesktop.Tests;

public sealed class ContinuousVoicePlaybackTests
{
    [Fact]
    public void DevicePositionCountsPcmButNotInsertedSilence()
    {
        var provider = new TrackedPcmWaveProvider();
        provider.Enqueue([1, 2, 3, 4]);

        var buffer = new byte[8];
        provider.Read(buffer, 0, 8);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 0, 0, 0, 0 }, buffer);
        Assert.Equal((1L, 1L), provider.Position(2));
        Assert.Equal((2L, 0L), provider.Position(8));
        provider.Enqueue([5, 6]);
        provider.Read(buffer, 0, 8);

        Assert.Equal((2L, 1L), provider.Position(8));
        Assert.Equal((3L, 0L), provider.Position(16));
    }

    [Fact]
    public void TimingSeparatesArrivalGapsFromInsertedSilenceWithoutChangingPcm()
    {
        var tick = System.Diagnostics.Stopwatch.Frequency;
        var provider = new TrackedPcmWaveProvider(48000, () => tick);
        provider.Enqueue([1, 2]);

        var buffer = new byte[4];
        provider.Read(buffer, 0, buffer.Length);

        Assert.Equal(new byte[] { 1, 2, 0, 0 }, buffer);
        provider.Read(buffer, 0, buffer.Length);

        Assert.Contains("insertedSilenceBytes=6", provider.TimingDiagnostic());
        Assert.Contains("longestSilenceBytes=6", provider.TimingDiagnostic());
        tick += System.Diagnostics.Stopwatch.Frequency / 2;
        provider.Enqueue([3, 4]);

        var diagnostic = provider.TimingDiagnostic();

        Assert.Contains("longestEnqueueGapMs=500", diagnostic);
        Assert.Contains("maxEnqueue100msBytes=2", diagnostic);
        provider.Read(buffer, 0, buffer.Length);

        Assert.Equal(new byte[] { 3, 4, 0, 0 }, buffer);
        Assert.Equal((2L, 0L), provider.Position(12));
    }

    [Fact]
    public void TimingRetainsOnlyABoundedArrivalWindowAndDoesNotCountRefusedAudio()
    {
        var tick = System.Diagnostics.Stopwatch.Frequency;
        var provider = new TrackedPcmWaveProvider(128, () => tick);

        for (var index = 0; index < 64; index++)
            provider.Enqueue([1, 2]);

        Assert.Contains("maxEnqueue100msBytes=128", provider.TimingDiagnostic());
        Assert.ThrowsAny<InvalidOperationException>(() => provider.Enqueue([3, 4]));
        Assert.Contains("receivedBytes=128", provider.TimingDiagnostic());
        provider.Read(new byte[128], 0, 128);
        provider.Enqueue([5, 6]);

        Assert.Contains("maxEnqueue100msBytes=128", provider.TimingDiagnostic());
    }

    [Fact]
    public void QueueRetainsOrderAcrossPartialReadsAndRejectsOverload()
    {
        var provider = new TrackedPcmWaveProvider(8);
        provider.Enqueue([1, 2, 3, 4]);
        provider.Enqueue([5, 6, 7, 8]);

        var overflow = Assert.ThrowsAny<InvalidOperationException>(() => provider.Enqueue([9, 10]));

        Assert.Equal("Voice playback fell behind. Check your audio device and connection, then start a new call.", overflow.Message);
        Assert.Contains("limitMs=1000", overflow.ToString());
        Assert.Contains("queuedBytes=8", overflow.ToString());

        var first = new byte[6];
        provider.Read(first, 0, first.Length);
        provider.Enqueue([9, 10]);

        var second = new byte[4];
        provider.Read(second, 0, second.Length);

        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, first);
        Assert.Equal(new byte[] { 7, 8, 9, 10 }, second);
        Assert.Equal((5L, 0L), provider.Position(10));
    }
}
