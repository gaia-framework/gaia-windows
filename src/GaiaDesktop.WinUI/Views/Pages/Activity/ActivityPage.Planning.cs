using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.ViewModels.Activity;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ActivityPage
{
    private static TextBox StepLines(string header, string value = "") => new()
    {
        Header = header,
        Text = value,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 100,
        MaxHeight = 240,
        PlaceholderText = "Check the release notes\nReview the test results"
    };

    private TextBlock ValidationNote()
    {
        var note = new TextBlock { Style = (Style)Resources["ValidationError"], Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Assertive);
        return note;
    }

    private static bool Valid(TextBlock note, string error)
    {
        note.Text = error;
        note.Visibility = Show(error.Length > 0);
        if (error.Length > 0)
            note.StartBringIntoView();

        return error.Length == 0;
    }

    private async void NewObjective(object sender, RoutedEventArgs args)
    {
        if (vm.Briefing is not { } reviewed)
            return;

        var panel = new StackPanel { Spacing = 10 };
        var title = new TextBox { Header = "Objective", MaxLength = 200 };
        var milestones = StepLines("Milestones · up to 50, one per line");
        var date = new CalendarDatePicker
        {
            Header = "Target date (optional)", PlaceholderText = "Choose a date", MinDate = vm.Now.ToLocalTime()
        };
        var clock = new TimePicker { Header = "Target time · device time", Time = TimeSpan.FromHours(17), Visibility = Visibility.Collapsed };
        var clear = new Button { Content = "Clear target", Visibility = Visibility.Collapsed };
        date.DateChanged += (_, _) => clock.Visibility = clear.Visibility = Show(date.Date.HasValue);
        clear.Click += (_, _) => date.Date = null;
        var error = ValidationNote();
        panel.Children.Add(Note($"Track progress across assignments in {reviewed.Destination.Label}. Each plan covers up to 16 milestones."));
        panel.Children.Add(title);
        var link = ObjectiveLink(panel, reviewed);
        panel.Children.Add(milestones);
        panel.Children.Add(Note("Use plain text for manual steps or a supported check such as pr owner/repo#123."));
        panel.Children.Add(date);
        panel.Children.Add(clock);
        panel.Children.Add(clear);
        panel.Children.Add(error);
        DateTimeOffset? target = null;
        bool Validate()
        {
            target = null;
            if (string.IsNullOrWhiteSpace(title.Text))
                return Valid(error, "Enter an objective.");

            var lines = ActivityPlanEditor.Lines(milestones.Text);
            if (lines.Distinct(StringComparer.Ordinal).Count() != lines.Length)
                return Valid(error, "Give each milestone a distinct name.");

            if (!TrySetTarget(date, clock, error, out target))
                return false;

            return Valid(error, ActivityPlanEditor.ValidateLines(milestones.Text, 50));
        }

        if (!await ShowAsync("New objective", panel, "Create objective", CancelLabel, Validate))
            return;

        var lines = ActivityPlanEditor.Lines(milestones.Text);
        var change = link?.SelectedItem is ActivityGoalLink { Id.Length: > 0 } selected
            ? ActivityChange.CreateLinkedObjective(title.Text, lines, selected.Id, target)
            : ActivityChange.CreateObjective(title.Text, lines, target);

        if (await ChangeAsync(reviewed, change))
            ShowLibrarySection(Objectives);
    }

    private bool TrySetTarget(CalendarDatePicker date, TimePicker clock, TextBlock error, out DateTimeOffset? target)
    {
        target = null;
        if (date.Date is { } chosen)
        {
            var local = chosen.Date.Add(clock.Time);
            if (TimeZoneInfo.Local.IsInvalidTime(local) || TimeZoneInfo.Local.IsAmbiguousTime(local))
                return Valid(error, "This time is skipped or repeated when clocks change. Choose another time.");

            target = new DateTimeOffset(local);
            if (target <= vm.Now)
                return Valid(error, "Choose a future date and time.");
        }

        return true;
    }

    private async void PlanNext(object sender, RoutedEventArgs args)
    {
        if (vm.Briefing is not { CanPlan: true } reviewed)
            return;

        var objective = new TextBox
        {
            Header = "What should GAIA achieve?", MaxLength = 500, TextWrapping = TextWrapping.Wrap,
            PlaceholderText = "Prepare for the next release"
        };
        var milestones = StepLines("Known steps · optional, one per line");
        var panel = new StackPanel { Spacing = 10 };
        var error = ValidationNote();
        panel.Children.Add(Note($"Create an editable draft in {reviewed.Destination.Label}. Leave the steps blank for a suggested outline."));
        panel.Children.Add(objective);
        panel.Children.Add(milestones);
        panel.Children.Add(Note("Use plain text for manual confirmation or a supported check such as pr owner/repo#123."));
        panel.Children.Add(error);
        bool Validate() => Valid(error, string.IsNullOrWhiteSpace(objective.Text)
            ? "Describe what GAIA should achieve." : ActivityPlanEditor.ValidateLines(milestones.Text, 16, true));

        if (!await ShowAsync("Plan next steps", panel, "Create draft", CancelLabel, Validate))
            return;

        var lines = ActivityPlanEditor.Lines(milestones.Text);
        await CreateDraftAsync(reviewed, ActivityChange.PlanNextSteps(objective.Text, lines.Length > 0 ? lines : null));
    }

    private async void PlanObjective(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: ObjectiveRow { CanPlan: true } row } &&
            vm.Briefing is { } reviewed && reviewed.Objectives.Contains(row))
            await CreateDraftAsync(reviewed, ActivityChange.PlanObjective(row.Goal.Id));
    }

    private async void UseRoutine(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { DataContext: RoutineRow { CanPlan: true } row } &&
            vm.Briefing is { } reviewed && reviewed.Routines.Contains(row))
            await PreviewRoutineAsync(reviewed, row);
    }

    private async void PlanRemaining(object sender, RoutedEventArgs args)
    {
        if (!vm.CanReplan || vm.Selected?.Assignment is not { } selected)
            return;

        var destination = vm.Resolve(selected.ProjectId, selected.AssistantId);
        await vm.LoadBriefingAsync(destination, token);
        Render();
        if (vm.CanReplan && vm.Briefing is { } reviewed && reviewed.Destination == destination &&
            ReferenceEquals(vm.Selected?.Assignment, selected))
            await CreateDraftAsync(reviewed, ActivityChange.Replan(new(selected.SourceId, selected.Revision)));
    }

    private async Task CreateDraftAsync(ActivityBriefing reviewed, ActivityChange change)
    {
        if (reviewed.State.Plan is { } existing && !await ShowAsync("Replace draft?",
            Note($"Replace “{existing.Title}” in {reviewed.Destination.Label}? Unsent edits will be lost."), "Replace draft", CancelLabel))
            return;

        if (!await ChangeAsync(reviewed, change) || vm.Briefing is not { HasPlan: true } next)
            return;

        await vm.OpenAsync(null, token);
        showBriefing = true;
        Render();
        BriefingPane.ChangeView(null, 0, null, true);
        await EditDraftAsync(next);
    }

    private async void DiscardBriefingDraft(object sender, RoutedEventArgs args)
    {
        if (vm.Briefing is { State.Plan: { } plan } reviewed &&
            await ShowAsync("Discard draft?", Note($"Remove “{plan.Title}” and any unsent edits? Existing assignments stay in place."), "Discard", CancelLabel))
            await ChangeAsync(reviewed, ActivityChange.DiscardPlan(plan.Id));
    }

    private async void EditBriefingDraft(object sender, RoutedEventArgs args)
    {
        if (vm.Briefing is { } reviewed)
            await EditDraftAsync(reviewed);
    }

    private async Task EditDraftAsync(ActivityBriefing reviewed)
    {
        if (reviewed is not { State.Plan: { } plan, Editor: { } editor })
            return;

        var panel = new StackPanel { Spacing = 10 };
        var title = new TextBox { Header = "Title", Text = editor.Title, MaxLength = 200 };
        var steps = StepLines("Steps · one per line", editor.Steps);
        var error = ValidationNote();
        var limit = plan.ChangeLimit is { } maximum && (maximum > 0 || plan.Permission != "track")
            ? $"  ·  Change limit {maximum}" : "";
        panel.Children.Add(Note($"{reviewed.Destination.Label}  ·  {ActivityRow.PermissionLabel(plan.Permission)}{limit}", true));
        foreach (var note in plan.Explanation)
            panel.Children.Add(Note(note));

        if (plan.Preserved.Count > 0)
        {
            panel.Children.Add(Note("Evidence from earlier work", true));
            panel.Children.Add(Note(string.Join(Environment.NewLine, editor.Evidence)));
        }

        if (plan.Removed.Count > 0)
        {
            panel.Children.Add(Note("Removed from the earlier plan", true));
            panel.Children.Add(Note(string.Join(Environment.NewLine, plan.Removed)));
        }

        panel.Children.Add(title);
        panel.Children.Add(steps);
        AddAdvice(panel, reviewed, next => reviewed = next, steps);
        panel.Children.Add(new Expander
        {
            Header = "How to link steps",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = Note("For a check or private preparation, start the line with “after 1,2: ” to wait for both earlier steps. Use “after none: ” to run independently.")
        });
        panel.Children.Add(Note("You’ll review the proposal before work starts. Unsent edits stay here until the draft changes or you leave Activity."));
        panel.Children.Add(error);
        var allowed = ActivityDraft.Permissions(vm.Capabilities).Contains(plan.Permission);
        if (!allowed)
            panel.Children.Add(Note("This permission is currently unavailable. Check the account limits and refresh Activity."));

        bool Validate()
        {
            editor.Title = title.Text;
            editor.Steps = steps.Text;
            return Valid(error, editor.Validate(vm.Capabilities?.MaxSteps ?? 16));
        }

        var accepted = await ShowAsync("Edit draft", panel, allowed ? "Create proposal" : "", "Keep draft",
            allowed ? Validate : null);
        if (disposed || !vm.Current)
            return;

        editor.Title = title.Text;
        editor.Steps = steps.Text;
        if (!accepted)
            return;

        var opened = await vm.ProposeBriefingPlanAsync(reviewed, token);
        Render(opened);
        if (opened)
            updates?.InvalidateActivity();
    }
}
