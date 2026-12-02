using System.Buffers.Binary;

namespace Gaia.Sdk.Voice;

public static class VoiceAudioFrame
{
    public static byte[] Encode(
        uint sequence,
        long sampleOffset,
        double capturedAtMs,
        ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length == 0 || pcm.Length > 4800 || pcm.Length % 2 != 0 || sampleOffset < 0 || sampleOffset > 9007199254740991 || !double.IsFinite(capturedAtMs) || capturedAtMs < 0)
            throw new ArgumentOutOfRangeException(nameof(pcm), "Invalid GAIA voice audio frame.");

        var result = new byte[32 + pcm.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(result, 0x56494147);
        result[4] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(6), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), sequence);
        BinaryPrimitives.WriteDoubleLittleEndian(result.AsSpan(12), sampleOffset);
        BinaryPrimitives.WriteDoubleLittleEndian(result.AsSpan(20), capturedAtMs);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(28), (uint)pcm.Length);
        pcm.CopyTo(result.AsSpan(32));

        return result;
    }
}
