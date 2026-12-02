using System;
using System.Globalization;
using Microsoft.UI.Xaml.Data;

namespace GaiaDesktop.WinUI.Common.Converters;

public sealed class DateTimeOffsetToLocalTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is DateTimeOffset timestamp
            ? timestamp.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : "Unknown";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotSupportedException();
    }
}
