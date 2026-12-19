using GaiaDesktop.Services.Voice;

namespace GaiaDesktop.Tests;

public class LiveH264EncoderTests
{
    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    public void WindowsEncoderProducesImmediateBaselinePicturesWithSelfContainedKeyframes(int fps)
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var encoder = new LiveH264Encoder(640, 360, fps);
        var pixels = new byte[640 * 360 * 3 / 2];
        Array.Fill(pixels, (byte)128);

        for (var index = 0; index <= fps; index++)
        {
            Array.Fill(pixels, (byte)(index + 20), 0, 640 * 360);
            var frame = encoder.Encode(pixels);
            Assert.InRange(frame.Length, 1, 131_072);
            if (index % fps != 0)
                continue;

            var sps = FindHeader(frame, 7);
            Assert.True(sps >= 0);
            Assert.Equal(66, frame[sps + 1]);
            Assert.Equal(31, frame[sps + 3]);
            var pps = FindHeader(frame, 8);
            Assert.True(pps > sps);
            Assert.True(FindHeader(frame, 5) > pps);
        }
    }

    private static int FindHeader(byte[] frame, int type)
    {
        for (var i = 3; i < frame.Length; i++)
        {
            if (frame[i - 3] == 0 && frame[i - 2] == 0 && frame[i - 1] == 1 && (frame[i] & 31) == type)
                return i;
        }

        return -1;
    }
}
