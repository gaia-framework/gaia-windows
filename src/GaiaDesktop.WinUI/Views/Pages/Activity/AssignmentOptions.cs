using System;
using System.Linq;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

internal sealed class AssignmentOptions
{
    private readonly ComboBox alerts;
    private readonly ToggleSwitch learning;
    private readonly AssignmentSettings original;

    internal StackPanel Panel { get; } = new() { Spacing = 12 };

    internal ActivityChange? Change
    {
        get
        {
            var mode = original.CanAlert ? AssignmentSettings.Modes.ElementAtOrDefault(alerts.SelectedIndex) : original.Alerts;
            return mode == null || mode == original.Alerts && learning.IsOn == original.Learning
                ? null : ActivityChange.Settings(mode, learning.IsOn);
        }
    }

    internal AssignmentOptions(AssignmentSettings settings, string destination)
    {
        original = settings;
        alerts = new ComboBox
        {
            Header = "Assignment alerts",
            ItemsSource = new[] { "Inbox only", "Important", "Important and completions" },
            SelectedIndex = Array.IndexOf(AssignmentSettings.Modes.ToArray(), settings.DisplayMode),
            IsEnabled = settings.CanAlert,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        learning = new ToggleSwitch { Header = "Learn from future outcomes", IsOn = settings.Learning };
        Panel.Children.Add(Paragraph($"Applies only to {destination} across your devices."));
        Panel.Children.Add(alerts);
        if (settings.CanAlert)
            Panel.Children.Add(Paragraph("Important alerts cover decisions, failures and uncertain results. Alerts respect quiet hours and daily limits."));

        Panel.Children.Add(Paragraph(settings.DeliveryHelp));
        Panel.Children.Add(learning);
        Panel.Children.Add(Paragraph("GAIA can suggest routines from future assignments here. Turning learning off clears learned outcomes and suggestions. Your saved routines stay available."));
    }

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
