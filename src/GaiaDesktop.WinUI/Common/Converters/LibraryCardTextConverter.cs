using System;
using Gaia.Sdk.Contracts.Dto.Media;
using Microsoft.UI.Xaml.Data;

namespace GaiaDesktop.WinUI.Common.Converters;

public sealed class LibraryCardTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not MediaDto media) return "";
        if (parameter as string == "recording") return RecordingSummary(media.MimeType, media.Duration);

        var kind = media.Type switch
        {
            "image" => "Image",
            "video" => "Video",
            "audio" => media.IsMusic ? "Music" : "Audio",
            "document" => "Document",
            _ => "File",
        };
        if (parameter as string == "kind")
        {
            var origin = media.Origin == "conversation_attachment" ? "chat" : media.Origin?.Replace('_', ' ');
            return string.IsNullOrWhiteSpace(origin) ? kind : $"{kind} · {origin}";
        }

        var title = DisplayTitle(media, kind);
        return parameter as string == "play" ? $"Play {title}" : title;
    }

    internal static string RecordingSummary(string mimeType, double? duration)
    {
        var format = mimeType switch
        {
            "audio/wav" or "audio/x-wav" => "WAV",
            "audio/mpeg" or "audio/mp3" => "MP3",
            "audio/mp4" or "audio/x-m4a" => "M4A",
            "audio/flac" => "FLAC",
            "audio/webm" => "WebM",
            "audio/ogg" => "Ogg",
            _ => "Audio",
        };
        if (duration is not (> 0 and < 86400)) return format;

        var seconds = (int)Math.Round(duration.Value);
        return $"{seconds / 60}:{seconds % 60:00} · {format}";
    }

    internal static string DisplayTitle(MediaDto media, string kind)
    {
        if (media.SongTitle is { Length: > 0 } title) return title;

        if (string.Equals(media.Origin, "generated", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(media.Prompt) ? $"Generated {kind.ToLowerInvariant()}" : media.Prompt.Trim();

        return string.IsNullOrWhiteSpace(media.FileName) ? kind : media.FileName;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
