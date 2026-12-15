using System;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightPreferencesView : UserControl
{
    public InsightPreferencesView() => InitializeComponent();

    public event EventHandler? SourcesRequested;
    public event EventHandler? DeliveryRequested;

    private void OpenDelivery(object sender, RoutedEventArgs args) => DeliveryRequested?.Invoke(this, EventArgs.Empty);

    private void OpenSources(object sender, RoutedEventArgs args) => SourcesRequested?.Invoke(this, EventArgs.Empty);

    internal void ShowSection(string section)
    {
        var supported = DataContext is InsightSettings { HasReliability: true };
        General.Visibility = Topics.Visibility = section == "General" ? Visibility.Visible : Visibility.Collapsed;
        Priorities.Visibility = section == "Priorities" && supported ? Visibility.Visible : Visibility.Collapsed;
        Important.Visibility = section == "Important" && supported ? Visibility.Visible : Visibility.Collapsed;
        Permissions.Visibility = section == "Sources" ? Visibility.Visible : Visibility.Collapsed;
        Channels.Visibility = Schedule.Visibility = section == "Delivery" ? Visibility.Visible : Visibility.Collapsed;
        Escalation.Visibility = section == "Delivery" && supported ? Visibility.Visible : Visibility.Collapsed;
        Availability.Visibility = section == "Availability" && DataContext is InsightSettings { HasFocus: true } or InsightSettings { HasAvailability: true }
            ? Visibility.Visible : Visibility.Collapsed;
        Exceptions.Visibility = section == "Availability" && supported ? Visibility.Visible : Visibility.Collapsed;
        Standing.Visibility = section == "Standing" && supported ? Visibility.Visible : Visibility.Collapsed;
        Learning.Visibility = section == "Learning" ? Visibility.Visible : Visibility.Collapsed;
        Models.Visibility = section == "Models" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UseLocalZone(object sender, RoutedEventArgs e)
    {
        var local = TimeZoneInfo.Local.Id;
        Zone.Text = TimeZoneInfo.TryConvertWindowsIdToIanaId(local, out var zone) ? zone : local;
    }
}
