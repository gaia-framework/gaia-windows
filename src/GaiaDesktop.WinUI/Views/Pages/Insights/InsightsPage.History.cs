using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightsPage
{
    private async void ShowDiagnostics(object sender, RoutedEventArgs args)
    {
        await viewModel.ShowChecksAsync(async checks =>
        {
            var last = checks.LastSweepAt is { } time ? $"{time.ToLocalTime():g}" : "No completed check";
            var lines = new List<string>
            {
                $"Last check · {last}",
                $"Pending checks · {checks.Pending}",
                $"Model requests today · {checks.ModelRequests}",
                $"Interruptions today · {checks.Interruptions}"
            };

            if (checks.StaleLease)
                lines.Add("An interrupted check is waiting for recovery.");

            foreach (var source in checks.Sources)
            {
                lines.Add("");
                lines.Add($"{source.Source} · {source.Status.Replace('_', ' ')}");
                if (source.CheckedAt is { } at)
                    lines.Add($"Checked {at.ToLocalTime():g}");
                if (source.RetryAt is { } retry)
                    lines.Add($"Retry after {retry.ToLocalTime():g}");
            }

            await ConfirmAsync("Check status", string.Join(Environment.NewLine, lines), "");
        }, token);
    }

    private async void ReviewHistory(object sender, RoutedEventArgs args)
    {
        await viewModel.ReviewEarlierAsync(ChooseCommitmentsAsync, token);
        ArrangePanels();
    }

    private async Task<IReadOnlyList<string>> ChooseCommitmentsAsync(InsightHistoryPreview preview)
    {
        if (dialog != null || token.IsCancellationRequested || !viewModel.Current || XamlRoot == null)
            return [];

        var options = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 20, 0) };
        options.Children.Add(new TextBlock
        {
            Text = "Choose open commitments from the last 30 days. These go to this inbox only, without notifications.",
            TextWrapping = TextWrapping.Wrap
        });

        var review = new ContentDialog
        {
            Title = "Review earlier commitments",
            RequestedTheme = ActualTheme,
            XamlRoot = XamlRoot,
            Content = new ScrollViewer { Content = options, MaxHeight = 360 },
            CloseButtonText = "Cancel",
            PrimaryButtonText = "Add to inbox",
            IsPrimaryButtonEnabled = false,
            DefaultButton = ContentDialogButton.Close
        };
        var selected = new HashSet<string>();
        foreach (var item in preview.Items)
        {
            var option = new CheckBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new TextBlock
                {
                    Text = $"{item.Title} · {item.ObservedAt.ToLocalTime():d}\n{item.Summary}\n{item.Source}",
                    TextWrapping = TextWrapping.Wrap
                }
            };
            option.Checked += (_, _) =>
            {
                selected.Add(item.Id);
                review.IsPrimaryButtonEnabled = selected.Count is > 0 and <= 50;
            };
            option.Unchecked += (_, _) =>
            {
                selected.Remove(item.Id);
                review.IsPrimaryButtonEnabled = selected.Count is > 0 and <= 50;
            };
            options.Children.Add(option);
        }

        dialog = review;
        try
        {
            return await review.ShowAsync() == ContentDialogResult.Primary && viewModel.Current && !token.IsCancellationRequested
                ? selected.ToArray() : [];
        }
        finally
        {
            dialog = null;
        }
    }
}
