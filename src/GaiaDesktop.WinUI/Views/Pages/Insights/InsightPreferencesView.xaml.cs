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
    public event EventHandler? AssignmentsRequested;

    private void OpenAssignments(object sender, RoutedEventArgs args) => AssignmentsRequested?.Invoke(this, EventArgs.Empty);

    private void OpenDelivery(object sender, RoutedEventArgs args) => DeliveryRequested?.Invoke(this, EventArgs.Empty);

    private void OpenSources(object sender, RoutedEventArgs args) => SourcesRequested?.Invoke(this, EventArgs.Empty);

    internal void ShowSection(string section)
    {
        var supported = DataContext is InsightSettings { HasReliability: true };
        General.Visibility = Topics.Visibility = Visible(section == "General");
        Priorities.Visibility = Visible(section == "Priorities" && supported);
        Important.Visibility = Visible(section == "Important" && supported);
        Permissions.Visibility = Visible(section == "Sources");
        Channels.Visibility = Schedule.Visibility = Visible(section == "Delivery");
        Escalation.Visibility = Visible(section == "Delivery" && supported);
        Availability.Visibility = Visible(section == "Availability" &&
            DataContext is InsightSettings { HasFocus: true } or InsightSettings { HasAvailability: true });
        Exceptions.Visibility = Visible(section == "Availability" && supported);
        Standing.Visibility = Visible(section == "Standing" && supported);
        Learning.Visibility = Visible(section == "Learning");
        Models.Visibility = Visible(section == "Models");
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
}
