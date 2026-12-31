using Gaia.Sdk.Contracts.Models.Model;

namespace GaiaDesktop.Shared.Services.Files;

public readonly record struct ChatFileDetails(long EncodedBytes, TimeSpan? AudioDuration = null,
    long? VideoBytes = null, long? AudioBytes = null, TimeSpan? VideoDuration = null)
{
    public long InlineBytes(ModelInputLimits? limits)
    {
        if (VideoBytes != null && limits?.MaxVideoUploadBytes is > 0) return 0;
        if (AudioBytes != null && ChatMediaAttachment.SupportsAudioUploads(limits)) return 0;

        return EncodedBytes;
    }
}

public static class ChatMediaAttachment
{
    private const int LegacyClipCount = 5;
    public const int MaximumEncodedBytes = 24 * 1024 * 1024;

    public static bool SupportsAudioUploads(ModelInputLimits? limits) =>
        limits is { UploadPartBytes: > 0, MaxAudioUploadBytes: > 0 };

    public static long MaximumWaveBytes(ModelInputLimits? limits)
    {
        if (SupportsAudioUploads(limits)) return limits!.MaxAudioUploadBytes!.Value;

        var budget = InlineBudget(limits, true) ?? MaximumEncodedBytes;
        return Math.Max(0, budget - "data:audio/wav;base64,".Length) / 4 * 3;
    }

    public static TimeSpan RecordingLimit(ModelInputLimits? limits)
    {
        // 16 kHz mono 16-bit PCM, leaving room for the WAV header.
        var seconds = Math.Max(0, MaximumWaveBytes(limits) - 1024) / 32000.0;
        if (limits?.MaxAudioRecordingSeconds is > 0 and int record) seconds = Math.Min(seconds, record);
        if (limits?.MaxAudioDurationSeconds is > 0 and int source) seconds = Math.Min(seconds, source);
        return TimeSpan.FromSeconds(seconds);
    }

    public static string? CountIssue(ModelInputLimits? limits, IEnumerable<string> kinds, int savedImages = 0)
    {
        int images = savedImages, videos = 0, audio = 0;
        foreach (var kind in kinds)
        {
            switch (kind)
            {
                case "image": images++; break;
                case "video": videos++; break;
                case "audio": audio++; break;
            }
        }

        if (MediaTypeIssue(limits, images, videos, audio) is { } issue)
            return issue;

        var total = limits?.MaxAttachments is > 0 ? limits.MaxAttachments : null;
        if (videos + audio > 0)
            total ??= LegacyClipCount;

        if (!total.HasValue || images + videos + audio <= total)
            return null;

        return total == 1 ? "Select only one attachment for this model." : $"Select up to {total} attachments for this model.";
    }

    private static string? MediaTypeIssue(ModelInputLimits? limits, int images, int videos, int audio)
    {
        if (limits?.MaxImages is > 0 and int maxImages && images > maxImages)
            return maxImages == 1 ? "Select only one image, including saved images." : $"Select up to {maxImages} images, including saved images.";

        if (limits?.MaxVideos is > 0 and int maxVideos && videos > maxVideos)
            return maxVideos == 1 ? "Select only one video." : $"Select up to {maxVideos} videos.";

        if (limits?.MaxAudioFiles is > 0 and int maxAudio && audio > maxAudio)
            return maxAudio == 1 ? "Select only one audio file." : $"Select up to {maxAudio} audio files.";

        return null;
    }

    public static int? InlineBudget(ModelInputLimits? limits, bool hasClips)
    {
        if (limits?.MaxInlineBytes is > 0 and long bytes)
            return (int)Math.Min(MaximumEncodedBytes, bytes);

        return hasClips ? MaximumEncodedBytes : null;
    }

    public static string DisplayBytes(long bytes)
    {
        if (bytes % (1024 * 1024 * 1024) == 0) return $"{bytes / (1024 * 1024 * 1024)} GiB";
        if (bytes % (1024 * 1024) == 0) return $"{bytes / (1024 * 1024)} MiB";
        if (bytes % 1_000_000 == 0) return $"{bytes / 1_000_000} MB";

        return $"{bytes:N0} bytes";
    }

    public static string HostedSizeMessage(long limit) =>
        $"Provider hosting accepts videos up to {DisplayBytes(limit)} each. Choose GAIA processing if available or use a smaller video.";

    public static string SizeMessage(int limit) =>
        $"Encoded attachments can total up to {DisplayBytes(limit)}. Remove a file or use a smaller one.";

    public static string Clock(TimeSpan duration) => duration.TotalHours >= 1
        ? $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}"
        : $"{duration.Minutes}:{duration.Seconds:00}";

    public static string? FileIssue(ModelInputLimits? limits, int budget, IEnumerable<ChatFileDetails> files)
    {
        long total = 0;
        foreach (var file in files)
        {
            if (limits?.MaxVideoUploadBytes is > 0 and long maxVideoBytes && file.VideoBytes > maxVideoBytes)
                return $"Choose MP4 files up to {DisplayBytes(maxVideoBytes)} each.";

            if (SupportsAudioUploads(limits) && file.AudioBytes > limits!.MaxAudioUploadBytes)
                return $"Choose audio files up to {DisplayBytes(limits.MaxAudioUploadBytes.Value)} each.";

            total += file.InlineBytes(limits);
            if (total > budget) return SizeMessage(budget);

            if (limits?.MaxAudioDurationSeconds is > 0 and int seconds && file.AudioDuration?.TotalSeconds > seconds)
                return $"Choose audio recordings up to {seconds:N0} seconds each.";
        }

        return null;
    }

    public static string? AudioMime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".wav" => "audio/wav",
        ".mp3" => "audio/mpeg",
        ".m4a" => "audio/mp4",
        ".ogg" => "audio/ogg",
        ".webm" => "audio/webm",
        _ => null,
    };

    public static string Kind(string path)
    {
        if (AudioMime(path) != null)
            return "audio";

        if (path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            return "video";

        return "image";
    }
}
