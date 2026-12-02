using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using System;

namespace GaiaDesktop.WinUI.Common.Converters
{
    public class IntermediateTextTypeToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => (value as string) == "intermediate_text" ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotImplementedException();
    }
}