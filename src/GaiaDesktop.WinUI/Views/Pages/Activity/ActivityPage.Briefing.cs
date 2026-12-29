using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ActivityPage
{
    private bool showBriefing;

    private void BriefingResized(object sender, SizeChangedEventArgs args)
    {
        var split = args.NewSize.Width >= 920;
        BriefingLayout.ColumnDefinitions[1].Width = split ? new GridLength(0.86, GridUnitType.Star) : new GridLength(0);
        BriefingLayout.ColumnSpacing = split ? 20 : 0;
        Grid.SetColumn(BriefingLibrary, split ? 1 : 0);
        Grid.SetRow(BriefingLibrary, split ? 0 : 1);
    }

    private async Task ShowBriefingAsync(ActivityDestination destination)
    {
        await vm.OpenAsync(null, token);
        await vm.LoadBriefingAsync(destination, token);
        showBriefing = vm.Briefing?.Destination.Scope == destination.Scope;
        Render();
        if (showBriefing && !disposed)
            BriefingPane.ChangeView(null, 0, null, true);
    }

    private async void AssignmentBriefing(object sender, RoutedEventArgs args)
    {
        if (vm.CanOpenBriefing && vm.Selected?.Assignment is { } selected)
            await ShowBriefingAsync(vm.Resolve(selected.ProjectId, selected.AssistantId));
    }

    private void OpenAssignmentDelivery(object sender, RoutedEventArgs args)
    {
        if (vm.CanAct && vm.Briefing?.Destination is { } selected)
            services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.InsightsPage,
                new InsightsPageVisit(new(selected.ProjectId, selected.AssistantId), true) { Delivery = true });
    }

    private async void OpenBriefedItem(object sender, RoutedEventArgs args)
    {
        if (!vm.CanAct || sender is not FrameworkElement { DataContext: BriefingRow item } ||
            vm.Briefing is not { } reviewed || !reviewed.Rows.Contains(item))
            return;

        if (item.Row.Item.Source == "delegation")
        {
            await vm.OpenLinkedAssignmentAsync(reviewed, item.Row.Item.SourceId, token);
            Render(true);
        }
        else
            await OpenSourceAsync(item.Row.Item);
    }

    private async void OpenLinkedAssignment(object sender, RoutedEventArgs args)
    {
        if (vm.Briefing is not { } reviewed || sender is not FrameworkElement element)
            return;

        var id = element.DataContext switch
        {
            LinkedAssignment link when reviewed.State.Goals.Any(goal => goal.AssignmentIds.Contains(link.Id)) => link.Id,
            ActivityLesson lesson when reviewed.State.Lessons.Contains(lesson) => lesson.AssignmentId,
            RoutineExecutionRow row when reviewed.Routines.Any(routine => routine.Recent.Contains(row)) =>
                row.Execution.AssignmentId,
            _ => null
        };

        if (id != null)
        {
            await vm.OpenLinkedAssignmentAsync(reviewed, id, token);
            Render(true);
        }
    }

    private async Task<bool> ChangeAsync(ActivityBriefing reviewed, ActivityChange change)
    {
        var changed = await vm.ChangeBriefingAsync(reviewed, change, token);
        Render();
        return changed && !disposed;
    }

    private async void MarkBriefingReviewed(object sender, RoutedEventArgs args)
    {
        if (vm.Briefing is { CanMark: true } reviewed &&
            await ChangeAsync(reviewed, ActivityChange.MarkReviewed(reviewed.State)))
            updates?.InvalidateAssignmentAlerts();
    }

    private async void EditBriefingSettings(object sender, RoutedEventArgs args)
    {
        if (vm.Briefing is not { } reviewed)
            return;

        var editor = new AssignmentOptions(reviewed.Settings, reviewed.Destination.Label);
        if (await ShowAsync("Alerts & learning", editor.Panel, "Save", CancelLabel) && editor.Change is { } change &&
            await ChangeAsync(reviewed, change))
            updates?.InvalidateAssignmentAlerts();
    }

    private async void ForgetLesson(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: ActivityLesson lesson } && vm.Briefing is { } reviewed &&
            reviewed.State.Lessons.Contains(lesson) && await ShowAsync("Forget outcome?",
                Note($"Remove “{lesson.Title}” from learning in {reviewed.Destination.Label}? The assignment stays in Activity."),
                "Forget", CancelLabel))
            await ChangeAsync(reviewed, ActivityChange.ForgetLesson(lesson.Id));
    }

    private async void DeleteRoutine(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: RoutineRow row } && vm.Briefing is { } reviewed &&
            reviewed.Routines.Contains(row) && await ShowAsync("Delete routine?",
                Note($"Delete “{row.Routine.Title}” and any draft based on it? Existing assignments stay in Activity."), "Delete", CancelLabel))
            await ChangeAsync(reviewed, ActivityChange.DeleteRoutine(row.Routine.Id));
    }

    private async void SuggestedRoutine(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: ActivitySuggestion suggestion } ||
            vm.Briefing is not { } reviewed || !reviewed.State.Suggestions.Contains(suggestion))
            return;

        var found = await vm.OpenLinkedAssignmentAsync(reviewed, suggestion.AssignmentId, token);
        Render(true);
        if (found && vm.CanSaveRoutine)
            await SaveRoutineAsync();
    }

    private async void SaveRoutine(object sender, RoutedEventArgs args) => await SaveRoutineAsync();

    private async Task SaveRoutineAsync()
    {
        if (!vm.CanSaveRoutine || vm.Selected?.Assignment is not { } selected)
            return;

        var destination = vm.Resolve(selected.ProjectId, selected.AssistantId);
        await vm.LoadBriefingAsync(destination, token);
        Render();
        if (!vm.CanSaveRoutine || vm.Briefing is not { } reviewed || reviewed.Destination != destination ||
            !ReferenceEquals(selected, vm.Selected?.Assignment))
            return;

        var title = new TextBox
        {
            Header = "Routine name", MaxLength = 200, Text = selected.Title[..Math.Min(200, selected.Title.Length)]
        };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Note($"Save one template for this assignment in {destination.Label}. Using it opens a new draft. Permissions and approvals never carry over."));
        panel.Children.Add(title);
        var error = ValidationNote();
        panel.Children.Add(error);
        panel.Children.Add(Note("Source steps", true));
        foreach (var step in vm.Selected.Evidence)
        {
            panel.Children.Add(Note(step.Title, true));
            if (step.Target.Length > 0)
                panel.Children.Add(Note(step.Target));
        }

        if (!await ShowAsync("Save routine", panel, "Save", CancelLabel,
            () => Valid(error, string.IsNullOrWhiteSpace(title.Text) ? "Enter a routine name." : "")))
            return;

        var saved = await vm.SaveRoutineAsync(reviewed, selected, title.Text, token);
        Render();
        if (saved && !disposed)
        {
            await vm.OpenAsync(null, token);
            showBriefing = true;
            Render();
            ShowLibrarySection(SavedRoutines);
        }
    }

    private async void ChangeObjective(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ObjectiveRow row, Tag: string action } ||
            vm.Briefing is not { } reviewed || !reviewed.Objectives.Contains(row))
            return;

        var goal = row.Goal;
        var clearsDraft = reviewed.State.Plan?.GoalId == goal.Id;
        var question = action switch
        {
            "advance" => ("Confirm milestone?", $"Confirm that you completed this milestone.\n\n{goal.Next}", "Confirm"),
            "finish" => ("Finish objective?", $"Mark “{goal.Title}” complete, even if milestones remain?", "Finish"),
            "deleteGoal" => ("Delete objective?", $"Remove “{goal.Title}” and its milestones?", "Delete"),
            "pause" when clearsDraft || goal.AssignmentIds.Count > 0 => ("Pause objective?", $"Pause “{goal.Title}”?", "Pause"),
            _ => default
        };

        var warning = clearsDraft ? "\n\nThis also removes the draft for this objective and any unsent edits." : "";
        if (goal.AssignmentIds.Count > 0)
            warning += "\n\nLinked assignments keep their current status. Stop or pause them separately in Activity.";

        if (question.Item1 != null && !await ShowAsync(question.Item1, Note(question.Item2 + warning), question.Item3, CancelLabel))
            return;

        await ChangeAsync(reviewed, ActivityChange.UpdateObjective(goal.Id, action));
    }

    private void ShowLibrarySection(Expander section)
    {
        if (section == SavedRoutines)
            Objectives.IsExpanded = false;

        section.IsExpanded = true;
        BriefingPane.UpdateLayout();
        if (Grid.GetRow(BriefingLibrary) == 0)
            BriefingPane.ChangeView(null, 0, null, true);
        else
            section.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
    }
}
