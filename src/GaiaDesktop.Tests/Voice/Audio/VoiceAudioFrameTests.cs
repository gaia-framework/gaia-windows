using Gaia.Sdk.Voice;
using Xunit;

namespace GaiaDesktop.Tests;

public sealed class VoiceAudioFrameTests
{
    [Fact]
    public void MatchesTheSharedGaiaV1FrameFixture()
    {
        var encoded = VoiceAudioFrame.Encode(7, 960, 40, new byte[] { 0, 128, 255, 127 });

        Assert.Equal("4741495601002000070000000000000000008E400000000000004440040000000080FF7F", Convert.ToHexString(encoded));
    }

    [Fact]
    public void RejectsIncompletePcmAndUnsafeSamplePositions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VoiceAudioFrame.Encode(0, 0, 0, new byte[3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => VoiceAudioFrame.Encode(0, -1, 0, new byte[2]));
        Assert.Throws<ArgumentOutOfRangeException>(() => VoiceAudioFrame.Encode(0, 0, double.NaN, new byte[2]));
    }
}
