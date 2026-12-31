namespace GaiaDesktop.Shared.Services.Files;

/// <summary>Reads EBML element boundaries and track types without decoding media frames.</summary>
public static class WebmAudioTracks
{
    public static bool IsAudioOnly(Stream stream)
    {
        if (!stream.CanSeek) return false;
        var end = stream.Length;
        if (!ReadElement(stream, end, out var header) || header.Id != 0x1A45DFA3) return false;
        var webm = false;
        Span<byte> docType = stackalloc byte[4];
        while (stream.Position < header.End)
        {
            if (!ReadElement(stream, header.End, out var field)) return false;
            if (field.Id == 0x4282 && field.End - stream.Position == 4)
            {
                stream.ReadExactly(docType);
                webm = docType.SequenceEqual("webm"u8);
            }
            stream.Position = field.End;
        }
        if (!webm) return false;
        while (stream.Position < end)
        {
            if (!ReadElement(stream, end, out var element)) return false;
            if (element.Id == 0x18538067) return ReadSegment(stream, element.End);
            stream.Position = element.End;
        }
        return false;
    }

    private static bool ReadSegment(Stream stream, long end)
    {
        while (stream.Position < end)
        {
            if (!ReadElement(stream, end, out var element)) return false;
            if (element.Id == 0x1654AE6B) return ReadTracks(stream, element.End);
            stream.Position = element.End;
        }
        return false;
    }

    private static bool ReadTracks(Stream stream, long end)
    {
        var audio = false;
        while (stream.Position < end)
        {
            if (!ReadElement(stream, end, out var track)) return false;
            if (track.Id == 0xAE)
            {
                if (!IsAudioTrack(stream, track.End)) return false;
                audio = true;
            }
            stream.Position = track.End;
        }
        return audio;
    }

    private static bool IsAudioTrack(Stream stream, long end)
    {
        var audio = false;
        while (stream.Position < end)
        {
            if (!ReadElement(stream, end, out var field)) return false;
            if (field.Id == 0x83)
            {
                if (audio || !ReadAudioType(stream, field.End)) return false;
                audio = true;
            }
            stream.Position = field.End;
        }
        return audio;
    }

    private static bool ReadAudioType(Stream stream, long end)
    {
        int length = (int)(end - stream.Position);
        if (length is < 1 or > 8) return false;

        long type = 0;
        for (var i = 0; i < length; i++)
            type = (type << 8) | (byte)stream.ReadByte();

        return type == 2;
    }

    private readonly record struct Element(long Id, long End);

    private static bool ReadElement(Stream stream, long end, out Element element)
    {
        element = default;
        if (!ReadVint(stream, end, false, out var id) || !ReadVint(stream, end, true, out var size)) return false;
        if (size == -1 && id != 0x18538067) return false;
        if (size > end - stream.Position) return false;
        element = new(id, size == -1 ? end : stream.Position + size);
        return true;
    }

    private static bool ReadVint(Stream stream, long end, bool size, out long value)
    {
        value = 0;
        if (stream.Position >= end) return false;
        int first = stream.ReadByte();
        if (first <= 0) return false;
        int mask = 0x80;
        int length = 1;
        while ((first & mask) == 0) { mask >>= 1; length++; }
        if (length > (size ? 8 : 4) || length - 1 > end - stream.Position) return false;
        value = size ? first & (mask - 1) : first;
        for (var i = 1; i < length; i++) value = (value << 8) | (byte)stream.ReadByte();
        if (size && value == (1L << (7 * length)) - 1) value = -1;
        return true;
    }
}
