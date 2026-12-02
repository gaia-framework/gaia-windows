using System;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace GaiaDesktop.WinUI.Common.Converters
{
    public class StatusToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var status = (value as string)?.ToLowerInvariant();
            return status switch
            {
                "connected" or "online" => new SolidColorBrush(Microsoft.UI.Colors.LimeGreen),
                "revoked" => new SolidColorBrush(Microsoft.UI.Colors.IndianRed),
                _ => new SolidColorBrush(Microsoft.UI.Colors.Gray),
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotImplementedException();
        }
    }
}
