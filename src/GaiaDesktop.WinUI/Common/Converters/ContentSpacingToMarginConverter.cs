using Gaia.Sdk.Contracts.Models.Chat;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using System;

namespace GaiaDesktop.WinUI.Common.Converters;

public sealed class ContentSpacingToMarginConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var spacing = value as MessageContentSpacing ?? new();
        return (parameter as string) switch
        {
            "Intermediate" => new Thickness(0, 0, 0, spacing.ChatIntermediateAfter),
            "Live" => new Thickness(0, spacing.LiveBefore, 0, spacing.LiveAfter),
            _ => new Thickness(0, spacing.ChatBefore, 0, 0),
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
