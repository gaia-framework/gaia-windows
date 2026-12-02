using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using System;

namespace GaiaDesktop.WinUI.Common.Converters
{
    public sealed class ConnectedOnlyVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var status = value?.ToString() ?? "";
            return string.Equals(status, "Connected", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();
    }
}
