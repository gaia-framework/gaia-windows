using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using System;

namespace GaiaDesktop.WinUI.Common.Converters
{
    public class BoolToSymbolIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            // parameter: "Plug,Link"
            var icons = (parameter as string)?.Split(',');
            if (icons == null || icons.Length != 2) return Symbol.Link;

            var symbolTrue = Enum.TryParse<Symbol>(icons[0], out var sTrue) ? sTrue : Symbol.Link;
            var symbolFalse = Enum.TryParse<Symbol>(icons[1], out var sFalse) ? sFalse : Symbol.Link;

            return (value is bool b && b) ? symbolTrue : symbolFalse;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
    }
}