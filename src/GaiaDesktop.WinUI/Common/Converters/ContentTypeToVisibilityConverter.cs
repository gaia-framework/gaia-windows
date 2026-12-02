using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace GaiaDesktop.WinUI.Common.Converters;

public sealed class ContentTypeToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string contentType
        && parameter is string expectedType
        && string.Equals(contentType, expectedType, StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
