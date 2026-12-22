using System;
using Gaia.Sdk.Integrations.Desk;
using Microsoft.UI.Xaml.Data;

namespace GaiaDesktop.WinUI.Common.Converters;

/// <summary>Distinguish namesakes without reading out private SDK record fields.</summary>
public sealed class DeskEntryNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value switch
    {
        DeskEntry entry when !string.IsNullOrWhiteSpace(entry.Email) => $"{entry.Title}, {entry.Email}",
        DeskEntry entry => entry.Title,
        _ => string.Empty
    };

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
