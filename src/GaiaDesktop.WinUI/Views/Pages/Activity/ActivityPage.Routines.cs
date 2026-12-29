using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ActivityPage
{
    private const string CancelLabel = "Cancel";

    private static ComboBox? ObjectiveLink(StackPanel panel, ActivityBriefing reviewed)
    {
        if (!reviewed.CanConfigure || reviewed.State.LinkableGoals is not { Count: > 0 } choices)
            return null;

        var picker = new ComboBox
        {
            Header = "Insights goal (optional)",
            ItemsSource = choices.Prepend(new ActivityGoalLink("", "No linked goal")).ToList(),
            DisplayMemberPath = nameof(ActivityGoalLink.Title),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = 0
        };
        panel.Children.Add(picker);
        panel.Children.Add(Note("GAIA checks for changes to the linked goal before continuing."));
        return picker;
    }

    private async void EditPlanningOptions(object sender, RoutedEventArgs args)
    {
        if (vm.Briefing is not { State.Planning: { } preferences } reviewed)
            return;

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note($"Planning in {reviewed.Destination.Label}. You still review each plan before work starts."));
        var plans = Option("Suggest steps for new plans", preferences.SuggestPlans);
        var revisions = Option("Suggest revisions when work changes", preferences.AutoReplan);
        var routines = Option("Suggest reusable routines", preferences.SuggestRoutines);
        var limit = new ComboBox
        {
            Header = "Maximum revisions per plan",
            ItemsSource = Enumerable.Range(0, preferences.Limit + 1).ToList(),
            SelectedIndex = preferences.MaxReplans,
            IsEnabled = revisions.IsOn && preferences.Limit > 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        revisions.IsEnabled = preferences.Limit > 0;
        revisions.Toggled += (_, _) =>
        {
            limit.IsEnabled = revisions.IsOn;
            if (revisions.IsOn && limit.SelectedIndex == 0 && preferences.Limit > 0)
                limit.SelectedIndex = 1;
        };
        limit.SelectionChanged += (_, _) =>
        {
            if (limit.SelectedIndex == 0)
                revisions.IsOn = false;
        };
        panel.Children.Add(plans);
        panel.Children.Add(revisions);
        panel.Children.Add(limit);
        panel.Children.Add(Note("Zero turns off revision suggestions. Reviewing a suggestion creates a draft."));
        panel.Children.Add(routines);
        panel.Children.Add(Note("Routine suggestions also need outcome learning in Alerts & learning."));

        if (await ShowAsync("Planning options", panel, "Save", CancelLabel) && limit.SelectedIndex >= 0)
        {
            var change = ActivityChange.Planning(plans.IsOn, revisions.IsOn && limit.SelectedIndex > 0,
                routines.IsOn, limit.SelectedIndex);
            await ChangeAsync(reviewed, change);
        }
    }

    private static ToggleSwitch Option(string header, bool enabled) => new() { Header = header, IsOn = enabled };

    private async void ReviewRecommendation(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: ActivityRecommendation item } &&
            vm.Briefing is { } reviewed && reviewed.Recommendations.Contains(item))
        {
            var source = new AssignmentRevision(item.AssignmentId, item.AssignmentRevision);
            await CreateDraftAsync(reviewed, ActivityChange.Replan(source));
        }
    }

    private static string ParameterExample(string kind) => kind switch
    {
        "repository" => "owner/repository",
        "pull" => "owner/repository#123",
        "package" => "package@1.2.3",
        "date" => "2027-03-21T10:00:00Z",
        "commit" => "Full 40-character commit SHA",
        "branch" => "release/1.2.3",
        "tag" => "v1.2.3",
        "file" => "File name",
        "path" => "Folder path",
        _ => "Leave blank for manual review"
    };

    private sealed record RoutineField(ActivityRoutineParameter Parameter, TextBox Input, TextBlock Error);

    private List<RoutineField> ParameterFields(StackPanel panel, ActivityRoutine routine)
    {
        var fields = new List<RoutineField>();
        foreach (var parameter in routine.Parameters ?? [])
        {
            var box = new TextBox
            {
                Header = Note(parameter.Label),
                Text = parameter.Value ?? "",
                PlaceholderText = ParameterExample(parameter.Kind),
                IsSpellCheckEnabled = false,
                // Keep the entire paste visible so an invalid target cannot be silently shortened.
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 104
            };
            AutomationProperties.SetName(box, parameter.Label);
            var error = ValidationNote();
            box.TextChanged += (_, _) =>
            {
                if (error.Visibility == Visibility.Collapsed || error.Text == RoutineRow.InputError(parameter, box.Text))
                    return;

                AutomationProperties.SetHelpText(box, "");
                Valid(error, "");
            };
            fields.Add(new(parameter, box, error));
            panel.Children.Add(new StackPanel { Spacing = 4, Children = { box, error } });
        }

        return fields;
    }

    private static Dictionary<string, string> ReadFields(List<RoutineField> fields) =>
        fields.ToDictionary(field => field.Parameter.Key, field => field.Input.Text.Trim(), StringComparer.Ordinal);

    private bool ValidateFields(List<RoutineField> fields)
    {
        foreach (var field in fields)
        {
            var error = RoutineRow.InputError(field.Parameter, field.Input.Text);
            if (error.Length == 0)
                continue;

            AutomationProperties.SetHelpText(field.Input, error);
            field.Error.Text = error;
            field.Error.Visibility = Visibility.Visible;
            field.Input.Focus(FocusState.Programmatic);
            // Wait for the focus scroll and new error row before revealing the complete field.
            field.Input.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (field.Input.IsLoaded && field.Error.Visibility == Visibility.Visible &&
                    dialog?.Content is ScrollViewer { Content: FrameworkElement form } viewport)
                {
                    var y = field.Input.TransformToVisual(form).TransformPoint(default).Y;
                    viewport.ChangeView(null, Math.Clamp(y, 0, viewport.ScrollableHeight), null, true);
                }
            });

            return false;
        }

        return true;
    }

    private async Task PreviewRoutineAsync(ActivityBriefing reviewed, RoutineRow row)
    {
        var routine = row.Routine;
        if (!row.CanEdit || routine.Parameters is not { Count: > 0 })
        {
            await CreateDraftAsync(reviewed, ActivityChange.UseRoutine(routine.Id));
            return;
        }

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note(routine.Title, true));
        panel.Children.Add(Note("Check each value before creating a draft. If any value is blank, you’ll get a manual checklist. Saved defaults stay unchanged."));
        var fields = ParameterFields(panel, routine);
        AddAdvice(panel, reviewed, next => reviewed = next, routine: routine);
        if (await ShowAsync("Use routine", panel, "Create draft", CancelLabel, () => ValidateFields(fields)))
            await CreateDraftAsync(reviewed, ActivityChange.UseRoutine(routine.Id, ReadFields(fields)));
    }

    private async void EditRoutine(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: RoutineRow { CanEdit: true } row } ||
            vm.Briefing is not { } reviewed || !reviewed.Routines.Contains(row) || row.Routine.Version is not int version)
            return;

        var routine = row.Routine;
        var panel = new StackPanel { Spacing = 10 };
        var title = new TextBox { Header = "Routine name", MaxLength = 200, Text = routine.Title };
        var enabled = Option("Available for new plans", routine.Enabled != false);
        panel.Children.Add(title);
        var nameError = ValidationNote();
        panel.Children.Add(nameError);
        panel.Children.Add(enabled);
        if (routine.Parameters?.Count > 0)
        {
            panel.Children.Add(Note("Saved defaults", true));
            panel.Children.Add(Note("Leave blank to clear a default. Never save passwords, tokens or private keys."));
        }

        var fields = ParameterFields(panel, routine);
        AddAdvice(panel, reviewed, next => reviewed = next, routine: routine);
        panel.Children.Add(Note("Changes create a new version and clear any draft based on this routine. Existing assignments keep their settings."));
        if (!await ShowAsync("Edit routine", panel, "Save version", CancelLabel,
            () => Valid(nameError, string.IsNullOrWhiteSpace(title.Text) ? "Enter a routine name." : "") && ValidateFields(fields)))
            return;

        var defaults = ReadFields(fields);
        var change = ActivityChange.EditRoutine(routine.Id, version, title.Text, defaults, enabled.IsOn);
        await ChangeAsync(reviewed, change);
    }

    private static FrameworkElement VersionDefaults(RoutineRevisionRow version)
    {
        if (version.Defaults.Count == 0)
        {
            var empty = Note(version.DefaultsLabel);
            empty.Margin = new Thickness(30, 0, 0, 8);
            return empty;
        }

        var defaults = new StackPanel { Spacing = 8 };
        foreach (var field in version.Defaults)
        {
            defaults.Children.Add(Note(field.Label, true));
            defaults.Children.Add(new TextBlock
            {
                Text = field.Value!,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true
            });
        }

        var section = new Expander
        {
            Header = version.DefaultsLabel,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(30, 0, 0, 8),
            Content = defaults
        };
        AutomationProperties.SetHelpText(section, version.Caption);
        return section;
    }

    private async void RoutineHistory(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: RoutineRow { CanRestore: true } row } ||
            vm.Briefing is not { } reviewed || !reviewed.Routines.Contains(row) || row.Routine.Version is not int current)
            return;

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note($"{row.Routine.Title} · Version {current}", true));
        panel.Children.Add(Note("Choose a version to restore its name, defaults and availability. This creates a new version and clears any draft based on this routine."));
        var versions = new StackPanel { Spacing = 6 };
        int? Choice() => versions.Children.OfType<RadioButton>().FirstOrDefault(option => option.IsChecked == true)?.Tag as int?;
        void UpdateRestore(object sender, RoutedEventArgs args)
        {
            if (dialog?.Content is ScrollViewer viewer && ReferenceEquals(viewer.Content, panel))
                dialog.IsPrimaryButtonEnabled = Choice() != null;
        }

        panel.Loaded += UpdateRestore;
        foreach (var entry in row.Routine.History!.Where(entry => entry.Version != current).OrderByDescending(entry => entry.Version))
        {
            var rowVersion = new RoutineRevisionRow(entry);
            var choice = new RadioButton { Content = Note(rowVersion.Caption), Tag = entry.Version };
            choice.Checked += UpdateRestore;
            AutomationProperties.SetName(choice, rowVersion.Caption);
            versions.Children.Add(choice);
            versions.Children.Add(VersionDefaults(rowVersion));
        }

        panel.Children.Add(versions);
        if (await ShowAsync("Routine versions", panel, "Restore", CancelLabel) && Choice() is int restore)
            await ChangeAsync(reviewed, ActivityChange.RestoreRoutine(row.Routine.Id, current, restore));
    }
}
