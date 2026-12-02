namespace GaiaDesktop.Shared.Services.Audio
{
    public static class AudioContentTypeDetector
    {
        public static string Resolve(ReadOnlySpan<byte> content, string? declaredContentType)
        {
            if (content.StartsWith("RIFF"u8) && content.Length >= 12 && content[8..].StartsWith("WAVE"u8))
            {
                return "audio/wav";
            }

            if (content.StartsWith("ID3"u8) || ContainsMpegFrameSync(content))
            {
                return "audio/mpeg";
            }

            if (content.StartsWith("OggS"u8))
            {
                return "audio/ogg";
            }

            if (content.StartsWith("fLaC"u8))
            {
                return "audio/flac";
            }

            if (content.Length >= 12 && content[4..].StartsWith("ftyp"u8))
            {
                return "audio/mp4";
            }

            if (content.Length >= 4 && content[0] == 0x1A && content[1] == 0x45 && content[2] == 0xDF && content[3] == 0xA3)
            {
                return "audio/webm";
            }

            var normalizedDeclaredType = declaredContentType?.Split(';', 2)[0].Trim();
            return !string.IsNullOrWhiteSpace(normalizedDeclaredType)
                && normalizedDeclaredType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
                    ? normalizedDeclaredType
                    : "application/octet-stream";
        }

        private static bool ContainsMpegFrameSync(ReadOnlySpan<byte> content)
        {
            var scanLength = Math.Min(content.Length - 1, 4096);
            for (var index = 0; index < scanLength; index++)
            {
                if (content[index] == 0xFF && (content[index + 1] & 0xE0) == 0xE0)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
