using System;
using System.Globalization;
using Gaia.Sdk.Workflows;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml.Data;

namespace GaiaDesktop.WinUI.Common.Converters;

public sealed class WorkflowDisplayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value switch
    {
        string profile => WorkflowsPageViewModel.RuntimeName(profile),
        int version => "Version " + version,
        WorkflowBinding binding => string.Join(" · ", Source(binding), $"v{binding.Version}", binding.Status),
        WorkflowExecution execution => string.Join(" · ", WorkflowsPageViewModel.Readable(execution.Status), $"v{execution.Version}",
            WorkflowsPageViewModel.RuntimeName(execution.RuntimeProfile), execution.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
        _ => ""
    };

    private static string Source(WorkflowBinding binding) => binding.Source["repository"]?.ToString()
        ?? binding.Source["recurrenceRule"]?.ToString()
        ?? binding.Source["event"]?.ToString()
        ?? binding.Source["id"]?.ToString()
        ?? binding.Source["kind"]?.ToString() ?? binding.Id;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
