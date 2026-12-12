using System;
using System.Collections.Generic;
using Gaia.Sdk.Contracts.Models.Memories;
using GaiaDesktop.Shared.ViewModels.Settings;
using Microsoft.UI.Xaml.Data;

namespace GaiaDesktop.WinUI.Common.Converters;

public sealed class MemoryMetadataConverter : IValueConverter
{
    internal Dictionary<string, string> ProjectNames { get; } = new(StringComparer.Ordinal);

    public object Convert(object value, Type targetType, object parameter, string language) => value switch
    {
        LearnedMemory memory => MemoryDisplay.Learned(memory, ProjectNames),
        MemoryItem memory => MemoryDisplay.Saved(memory, ProjectNames),
        MemorySupport support => MemoryDisplay.Evidence(support),
        _ => string.Empty
    };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
