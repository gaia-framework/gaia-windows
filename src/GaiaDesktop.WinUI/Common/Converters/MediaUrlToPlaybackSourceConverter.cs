using System;
using Microsoft.UI.Xaml.Data;
using Windows.Media.Core;

namespace GaiaDesktop.WinUI.Common.Converters;

public sealed class MediaUrlToPlaybackSourceConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, string language)
    {
        return value is string url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? MediaSource.CreateFromUri(uri)
            : null;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
