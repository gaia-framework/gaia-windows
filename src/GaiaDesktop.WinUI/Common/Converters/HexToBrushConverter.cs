using Microsoft.UI;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using Windows.UI;

namespace GaiaDesktop.WinUI.Common.Converters
{
    public sealed class HexToBrushConverter : IValueConverter
    {
        private static readonly Dictionary<string, SolidColorBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var hex = value as string;
            if (string.IsNullOrWhiteSpace(hex))
                return new SolidColorBrush(Colors.Transparent);

            hex = hex.Trim();

            if (Cache.TryGetValue(hex, out var cached))
                return cached;

            var brush = new SolidColorBrush(ParseHexColor(hex));
            Cache[hex] = brush;
            return brush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
            => throw new NotSupportedException();

        private static Color ParseHexColor(string hex)
        {
            // Supports: #RRGGBB or #AARRGGBB
            if (hex.StartsWith('#'))
                hex = hex.Substring(1);

            byte a = 255, r = 0, g = 0, b = 0;

            if (hex.Length == 6)
            {
                r = System.Convert.ToByte(hex.Substring(0, 2), 16);
                g = System.Convert.ToByte(hex.Substring(2, 2), 16);
                b = System.Convert.ToByte(hex.Substring(4, 2), 16);
                return Color.FromArgb(a, r, g, b);
            }

            if (hex.Length == 8)
            {
                a = System.Convert.ToByte(hex.Substring(0, 2), 16);
                r = System.Convert.ToByte(hex.Substring(2, 2), 16);
                g = System.Convert.ToByte(hex.Substring(4, 2), 16);
                b = System.Convert.ToByte(hex.Substring(6, 2), 16);
                return Color.FromArgb(a, r, g, b);
            }

            return Colors.Transparent;
        }
    }
}
