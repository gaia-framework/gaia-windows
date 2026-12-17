using System;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightPlanningForm : UserControl
{
    public InsightPlanningForm(InsightPlanningEditor editor)
    {
        InitializeComponent();
        DataContext = editor;
        FocusGoal.Visibility = editor.FocusOptions.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (editor.FocusOptions.Count > 0)
            FocusGoal.SelectedIndex = 0;

        Mode.SelectedIndex = 0;
    }

    public string? GoalId => FocusGoal.SelectedItem is InsightPlanningOption { Value.Length: > 0 } selected ? selected.Value : null;

    private string? Choice => (Mode.SelectedItem as InsightPlanningOption)?.Value;

    private void ChangeMode(object sender, SelectionChangedEventArgs args)
    {
        Start.Visibility = Choice is "until" or "target" or "delay_start" or "dependency" or "busy"
            ? Visibility.Visible : Visibility.Collapsed;
        End.Visibility = Choice == "busy" ? Visibility.Visible : Visibility.Collapsed;
        Step.Visibility = Choice == "effort" ? Visibility.Visible : Visibility.Collapsed;
        Other.Visibility = Choice == "prioritize" ? Visibility.Visible : Visibility.Collapsed;
        Minutes.Visibility = Choice is "minutes" or "effort" ? Visibility.Visible : Visibility.Collapsed;
        Error.Visibility = Visibility.Collapsed;
    }

    public bool Validate(DateTimeOffset now)
    {
        // Read the text so invalid input cannot silently reuse the last valid number.
        var value = int.TryParse(Minutes.Text, out var minutes) ? minutes : double.NaN;
        Error.Text = ((InsightPlanningEditor)DataContext).Validate(Choice, value,
            Step.SelectedItem as InsightStepRow, Other.SelectedItem as InsightGoalCard, now);
        Error.Visibility = Error.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (Error.Text.Length > 0)
        {
            FrameworkElementAutomationPeer.FromElement(Error)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            return false;
        }

        return true;
    }
}
