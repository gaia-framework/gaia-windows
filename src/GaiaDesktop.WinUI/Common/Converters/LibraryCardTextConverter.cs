using System;
using Gaia.Sdk.Contracts.Dto.Media;
using Microsoft.UI.Xaml.Data;

namespace GaiaDesktop.WinUI.Common.Converters;

public sealed class LibraryCardTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not MediaDto media) return "";
        var kind = media.Type switch { "image" => "Image", "video" => "Video", "audio" => "Audio", "document" => "Document", _ => "File" };
        if (parameter as string == "kind")
        {
            return string.IsNullOrWhiteSpace(media.Origin) ? kind : $"{kind} · {media.Origin}";
        }

        return DisplayTitle(media, kind);
    }

    internal static string DisplayTitle(MediaDto media, string kind)
    {
        if (string.Equals(media.Origin, "generated", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(media.Prompt) ? $"Generated {kind.ToLowerInvariant()}" : media.Prompt.Trim();

        return string.IsNullOrWhiteSpace(media.FileName) ? kind : media.FileName;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
