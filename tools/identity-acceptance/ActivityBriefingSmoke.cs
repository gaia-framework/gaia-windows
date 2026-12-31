#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.ViewModels.Activity;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private const string ApproveAction = "approve";
    private const string EditDraftLabel = "Edit draft";
    private const string EditRoutineLabel = "Edit routine";

    private static async Task VerifyActivityBriefingAsync(INavigationService navigation, ActivityClient api)
    {
        var initial = await api.GetContinuityAsync();
        var inspect = Environment.GetEnvironmentVariable("GAIA_ACTIVITY_INSPECT_ID");
        var inspectOnly = Environment.GetEnvironmentVariable("GAIA_ACTIVITY_INSPECT_ONLY") == "true";
        if (inspect != null)
            Require(Guid.TryParseExact(inspect, "D", out _), "Use one exact assignment id.");
        else if (!inspectOnly)
            Require(initial.Plan == null, "Remove any outstanding draft on the disposable owner first.");
        var frame = new Frame();
        navigation.MainFrame = frame;
        var surface = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" RequestedTheme="Dark" Background="{ThemeResource SolidBackgroundFillColorBaseBrush}" />
            """);
        surface.Children.Add(frame);
        var window = new Window { Content = surface, Title = "GAIA Activity acceptance" };
        typeof(App).GetProperty(nameof(MainWindow))!.SetValue(null, window);
        window.AppWindow.MoveAndResize(new(-3500, 30, 1280, 960));
        window.Activate();
        frame.Navigate(typeof(ActivityPage), inspect);
        await Until(() => frame.Content is ActivityPage { IsLoaded: true });
        var page = (ActivityPage)frame.Content;
        var vm = (ActivityViewModel)page.DataContext;
        var scenario = new ActivityScenario(frame, surface, window, page, vm, api, initial);
        await scenario.VerifyAsync(inspect, inspectOnly);
    }

    private sealed class ActivityScenario(Frame frame, Grid surface, Window window, ActivityPage page,
        ActivityViewModel vm, ActivityClient api, ActivityContinuity initial)
    {
        public async Task VerifyAsync(string? inspect, bool inspectOnly)
        {
            if (inspect != null)
            {
                await InspectAssignmentAsync(inspect);
                return;
            }

            var tabs = (SelectorBar)page.FindName("Tabs");
            var pane = (ScrollViewer)page.FindName("BriefingPane");
            await Until(() => !vm.Busy && vm.SupportsBriefing);
            tabs.SelectedItem = (SelectorBarItem)page.FindName("BriefingTab");
            await Until(() => !vm.Busy && pane.Visibility == Visibility.Visible);
            await Shot(page, "briefing-initial.png");
            Require((await api.GetContinuityAsync()).Since == initial.Since, "Viewing the briefing advanced the checkpoint.");

            if (inspectOnly)
            {
                Require(vm.Briefing != null, "Missing briefing.");
                window.AppWindow.Resize(new(470, 850));
                surface.RequestedTheme = ElementTheme.Light;
                await Shot(page, "briefing-compact.png");
                Trace("Verified current Activity briefing without changing any assignments.");
                return;
            }

            var title = "Review the release checklist " + Guid.NewGuid().ToString("N")[..6];
            var routine = "Release checklist " + title[^6..];
            var objectives = (Expander)page.FindName("Objectives");
            var routines = (Expander)page.FindName("SavedRoutines");
            if (Environment.GetEnvironmentVariable("GAIA_ACTIVITY_INSPECT_ROUTINE") is { } routineId)
            {
                await InspectRoutineAsync(routines, routineId);
                return;
            }

            await VerifySettingsAsync(pane);
            var (goal, id) = await VerifyProposalAsync(pane, objectives, title);
            await VerifyManualStepAsync(pane, id);
            await VerifySavedRoutineAsync(pane, objectives, routines, routine, id);
            await VerifyMilestonesAsync(objectives, goal);
            await VerifyCheckpointAsync(pane);
            await RestoreSettingsAsync(routine);
        }

        private async Task InspectAssignmentAsync(string inspect)
        {
            await Until(() => !vm.Busy && vm.Selected?.Assignment?.SourceId == inspect);
            var assignment = Required(vm.Selected?.Assignment);
            var verified = await api.GetAsync(inspect);
            Require(assignment.Revision == verified.Revision && assignment.Status == verified.Status,
                "The assignment changed while opening the page.");
            await Shot(page, "assignment-detail.png");
            var decision = assignment.Status switch { "review" => ApproveAction, "completed" => "audit", _ => null };
            if (decision != null && vm.CanAct && Desc<Button>(page).FirstOrDefault(button =>
                button.IsEnabled && button.IsLoaded && button.DataContext is ActivityDecision { Warning: not null } choice &&
                choice.Command == decision) is { } review)
            {
                Invoke(review);
                var preview = await Prompt(decision == ApproveAction ? "Review change" : "Check daily");
                Require(preview.PrimaryButtonText == (decision == ApproveAction ? "Approve this change" : "Check daily"),
                    "Missing explicit confirmation.");
                Require(preview.DefaultButton == ContentDialogButton.Close, "Approval must be an explicit choice.");
                await Shot(preview, decision == ApproveAction ? "review-change.png" : "review-audit.png");
                preview.Hide();
                await Until(() => OpenDialog(frame) == null);
                Trace("Viewed the exact confirmation and closed its review without approving.");
            }

            window.AppWindow.Resize(new(470, 850));
            surface.RequestedTheme = ElementTheme.Light;
            await Shot(page, "assignment-compact.png");
            Trace($"Verified assignment {inspect}, revision {verified.Revision}, status {verified.Status}.");
        }

        private async Task InspectRoutineAsync(Expander routines, string routineId)
        {
            Require(Guid.TryParseExact(routineId, "D", out _), "Use one exact routine ID.");
            routines.IsExpanded = true;
            var target = Required(vm.Briefing).Routines.Single(row => row.Routine.Id == routineId);
            var recent = target.Recent[0];
            var snapshot = Required(target.Routine.History).First(entry => entry.Parameters?.Any(field =>
                !string.IsNullOrWhiteSpace(field.Value)) ?? false);
            var field = Required(snapshot.Parameters).First(item => !string.IsNullOrWhiteSpace(item.Value));
            if (target.Routine.Parameters is { Count: > 0 })
                await CheckRoutineInputsAsync(routines, routineId, target);

            Invoke(await Find(routines, "Versions", context => context is RoutineRow row && row.Routine.Id == routineId));
            var versions = await Prompt("Routine versions");
            var section = Desc<Expander>(versions).First(block =>
                AutomationProperties.GetHelpText(block) == new RoutineRevisionRow(snapshot).Caption);
            section.IsExpanded = true;
            Require(!versions.IsPrimaryButtonEnabled, "Restore enabled without a selected version.");
            await Until(() => Desc<TextBlock>(section).Any(text => text.Text == field.Value));
            await Shot(versions, "saved-defaults.png");
            versions.Hide();
            await Ready(() => vm.Briefing != null);
            Expander Section(string header) => Desc<Expander>(routines).Single(block =>
                block.Header as string == header && block.DataContext is RoutineRow row && row.Routine.Id == routineId);
            if (target.LongPreview)
            {
                var steps = Section(target.StepsTitle);
                Require(!steps.IsExpanded, "A long outline hid the routine controls.");
                steps.IsExpanded = true;
                await Until(() => Desc<TextBlock>(steps).Any(text => text.Text == target.Steps));
                steps.IsExpanded = false;
            }
            var history = Section("Recent assignments");
            history.IsExpanded = true;
            var link = await FindExecution();
            link.StartBringIntoView();
            await Task.Delay(500);
            await Shot(page, "recent-assignments.png");
            window.AppWindow.Resize(new(470, 850));
            surface.RequestedTheme = ElementTheme.Light;
            await Task.Delay(400);
            link.StartBringIntoView();
            await Task.Delay(500);
            await Shot(page, "recent-compact.png");
            Invoke(link);
            await Ready(() => vm.Selected?.Assignment?.SourceId == recent.Execution.AssignmentId);
            Require(vm.Selected?.Assignment?.Status == recent.Execution.Status, "Opened the wrong status.");
            Require((await api.GetContinuityAsync()).Revision == initial.Revision, "Inspection changed the routine.");
            await Shot(page, "linked-execution.png");
            Trace("Verified version defaults and navigated to a recent assignment without changing it.");

            async Task<Button> FindExecution()
            {
                Button? execution = null;
                await Until(() =>
                {
                    execution = Desc<Button>(history).FirstOrDefault(button =>
                        button.DataContext is RoutineExecutionRow item && item == recent && button.IsLoaded);
                    return execution != null;
                });
                return execution!;
            }
        }

        private async Task CheckRoutineInputsAsync(Expander routines, string routineId, RoutineRow target)
        {
            Invoke(await Find(routines, EditRoutineLabel, context => context is RoutineRow row && row.Routine.Id == routineId));
            var editor = await Prompt(EditRoutineLabel);
            var invalidField = Desc<TextBox>(editor).First(box => box.AcceptsReturn);
            var originalValue = invalidField.Text;
            invalidField.Text = new string('x', 161);
            await Task.Yield();
            Accept(editor);
            await Until(() => OpenDialog(frame) == editor && invalidField.Text.Length == 161 &&
                AutomationProperties.GetHelpText(invalidField).Contains("160 characters", StringComparison.Ordinal));
            invalidField.Text = "invalid\tinput";
            await Until(() => string.IsNullOrEmpty(AutomationProperties.GetHelpText(invalidField)));
            Accept(editor);
            await Until(() => OpenDialog(frame) == editor && invalidField.FocusState != FocusState.Unfocused &&
                Desc<TextBlock>(invalidField.Parent).Any(text =>
                    text.Text.Contains("without tabs", StringComparison.Ordinal) && text.Visibility == Visibility.Visible));
            await Shot(editor, "invalid-routine.png");
            CheckErrorVisible(editor, invalidField);
            invalidField.Text = originalValue;
            await Until(() => string.IsNullOrEmpty(AutomationProperties.GetHelpText(invalidField)));
            editor.Hide();
            await Ready(() => vm.Briefing != null);
            Trace("Invalid routine input was caught in the editor without writing a version.");

            var parameters = target.Routine.Parameters ?? throw new InvalidOperationException("Routine parameters are missing.");
            if (target.CanPlan && parameters[^1].Kind == "date")
            {
                Invoke(await Find(routines, "Use routine", context => context is RoutineRow row && row.Routine.Id == routineId));
                var preview = await Prompt("Use routine");
                preview.RequestedTheme = ElementTheme.Light;
                var date = Desc<TextBox>(preview).Last(box => box.AcceptsReturn);
                date.Text = "2027-02-30T01:02:03Z";
                await Task.Yield();
                Accept(preview);
                await Until(() => OpenDialog(frame) == preview && date.FocusState != FocusState.Unfocused &&
                    AutomationProperties.GetHelpText(date).Contains("valid date", StringComparison.Ordinal));
                await Shot(preview, "invalid-date.png");
                CheckErrorVisible(preview, date);
                preview.Hide();
                await Ready(() => vm.Briefing != null);
                Trace("Invalid calendar day was caught before creating a draft.");
            }
        }

        private async Task VerifySettingsAsync(ScrollViewer pane)
        {
            Invoke(await Find(pane, "Alerts & learning"));
            var settings = await Prompt("Alerts & learning");
            Desc<ComboBox>(settings).Single().SelectedIndex = 2;
            Desc<ToggleSwitch>(settings).Single().IsOn = true;
            await Shot(settings, "assignment-alerts.png");
            Accept(settings);
            await Ready(() => vm.Briefing?.State is { Learning: true, Alerts: "all" });
            Require(await api.GetContinuityAsync() is { Learning: true, Alerts: "all" }, "Settings were not saved.");

            if (initial.Planning != null)
            {
                Invoke(await Find(pane, "Planning options"));
                var planning = await Prompt("Planning options");
                var suggestion = Desc<ToggleSwitch>(planning).First(box => box.Header as string == "Suggest steps for new plans");
                suggestion.IsOn = !initial.Planning.SuggestPlans;
                await Shot(planning, "planning-options.png");
                Accept(planning);
                await Ready(() => vm.Briefing?.State.Planning?.SuggestPlans == !initial.Planning.SuggestPlans);
                Require((await api.GetContinuityAsync()).Planning?.SuggestPlans == !initial.Planning.SuggestPlans,
                    "Planning options were not saved.");
            }
        }

        private async Task<(ActivityObjective Goal, string Id)> VerifyProposalAsync(ScrollViewer pane, Expander objectives, string title)
        {
            Invoke(await Find(pane, "New objective"));
            var goalEditor = await Prompt("New objective");
            Desc<TextBox>(goalEditor).First(box => box.Header as string == "Objective").Text = title;
            Desc<TextBox>(goalEditor).First(box => box.AcceptsReturn).Text = "Read the release notes\nReview the checklist";
            Desc<CalendarDatePicker>(goalEditor).Single().Date = vm.Now.AddDays(7);
            await Shot(goalEditor, "objective.png");
            Accept(goalEditor);
            await Ready(() => vm.Briefing?.State.Goals.Any(goal => goal.Title == title && goal.TargetAt != null) ?? false);
            var goal = Required(vm.Briefing).State.Goals.First(g => g.Title == title);
            objectives.IsExpanded = true;
            bool MatchesGoal(object context) => context is ObjectiveRow row && row.Goal.Id == goal.Id;
            Invoke(await Find(objectives, "Plan next steps", MatchesGoal));
            var draft = await Prompt(EditDraftLabel);
            Require(vm.Briefing.State.Plan?.GoalId == goal.Id && vm.Selected == null, "A draft started work or lost its objective.");
            // Simulate another device replacing the draft while the native review dialog remains open.
            var typed = Desc<TextBox>(draft).First(box => box.AcceptsReturn);
            typed.Text = "Stale notes";
            var replaced = await api.UpdateContinuityAsync(vm.Briefing.State.Revision, ActivityChange.PlanObjective(goal.Id));
            Require(replaced.Plan != null && replaced.Plan.Id != vm.Briefing.State.Plan.Id, "The second preview was not distinct.");
            await Task.Delay(650);
            Require(OpenDialog(frame) == draft && typed.Text == "Stale notes", "A refresh overwrote the open editor.");
            Accept(draft);
            await Ready(() => vm.Briefing?.State.Plan?.Id == replaced.Plan.Id);
            var latest = await api.GetContinuityAsync();
            Require(vm.Selected == null && latest.Plan?.Id == replaced.Plan.Id && latest.Revision == replaced.Revision &&
                latest.Goals.Single(item => item.Id == goal.Id).AssignmentIds.Count == 0,
                "A stale submission applied to the replacement plan.");
            await Shot(page, "draft-conflict.png");
            Invoke(await Find(pane, EditDraftLabel));
            draft = await Prompt(EditDraftLabel);
            Require(Desc<TextBox>(draft).First(box => box.AcceptsReturn).Text != "Stale notes",
                "Another plan inherited the discarded preview's edits.");
            Trace("A second device replaced the reviewed draft. Stale confirmation produced no proposal or write.");
            Desc<TextBox>(draft).First(box => box.AcceptsReturn).Text = "Review the release notes";
            await Shot(draft, "draft-review.png");
            Accept(draft);
            await Ready(() => vm.Selected?.Assignment?.Status == "proposed");
            var selected = Required(vm.Selected?.Assignment);
            var id = selected.SourceId;
            Require(selected.Title == title && selected.Permission == "track" && selected.ProjectId == null &&
                selected.AssistantId == null && selected.Steps is [{ Kind: "manual", Label: "Review the release notes" }],
                "Only an exact personal, manual test proposal can be started.");
            Require((await api.GetAsync(id)).Status == "proposed", "Proposal started before confirmation.");
            Require((await api.GetContinuityAsync()).Goals.Single(g => g.Id == goal.Id).AssignmentIds.Contains(id),
                "Missing link to objective.");
            await Shot(page, "proposal.png");
            return (goal, id);
        }

        private async Task VerifyManualStepAsync(ScrollViewer pane, string id)
        {
            Invoke(await Find(page, "Start assignment"));
            Accept(await Prompt("Start assignment"));
            await Ready(() => vm.Selected?.Item.Status != "proposed");
            if (Required(vm.Selected).Item.Status != "waiting")
            {
                Invoke(await Find(page, "Check again"));
                await Ready(() => vm.Selected?.Item.Status == "waiting");
            }

            Invoke(await Find(page, "Confirm step"));
            Accept(await Prompt("Confirm step"));
            await Ready(() => vm.Selected?.Item.Status == "completed");
            Require((await api.GetAsync(id)).Steps.Single().Status == "confirmed", "Missing manual receipt.");
            await Shot(page, "completed.png");
            Invoke(await Find(page, "Replan"));
            var successor = await Prompt(EditDraftLabel);
            Require(vm.Briefing?.State.Plan is { Preserved.Count: 1 } next && next.SourceId == id,
                "A completed assignment lost its receipt during replanning.");
            await Shot(successor, "replan.png");
            successor.Hide();
            await Ready(() => vm.Briefing.HasPlan);
            Invoke(await Find(pane, "Discard draft"));
            Accept(await Prompt("Discard draft?"));
            await Ready(() => !vm.Briefing.HasPlan);
            Require(vm.Briefing.State.Lessons.Any(lesson => lesson.AssignmentId == id), "No learned outcome.");
            Trace("Reviewed the exact proposal, started and confirmed one manual step, verified the receipt, replanned and discarded.");
        }

        private async Task VerifySavedRoutineAsync(ScrollViewer pane, Expander objectives, Expander routines,
            string routine, string id)
        {
            var outcomes = Desc<Expander>(pane).Single(item => item.Header as string == Required(vm.Briefing).LessonsTitle);
            outcomes.IsExpanded = true;
            Invoke(await Find(outcomes, "Open assignment", context => context is ActivityLesson lesson && lesson.AssignmentId == id));
            await Ready(() => vm.Selected?.Assignment?.SourceId == id);
            outcomes.IsExpanded = false;
            Invoke(await Find(page, "Save routine"));
            var saver = await Prompt("Save routine");
            Desc<TextBox>(saver).Single(box => box.Header as string == "Routine name").Text = routine;
            Accept(saver);
            await Ready(() => Required(vm.Briefing).State.Routines.Any(r => r.Title == routine));
            Require(routines.IsExpanded && !objectives.IsExpanded, "The saved routine was hidden below the objective list.");
            await Shot(page, "saved-routine.png");
            if (initial.Planning != null)
            {
                Invoke(await Find(routines, EditRoutineLabel, context => context is RoutineRow row && row.Routine.Title == routine));
                var edit = await Prompt(EditRoutineLabel);
                var updatedTitle = routine + " updated";
                Desc<TextBox>(edit).Single(box => box.Header as string == "Routine name").Text = updatedTitle;
                Desc<ToggleSwitch>(edit).Single().IsOn = false;
                await Shot(edit, "edit-routine.png");
                Accept(edit);
                await Ready(() => Required(vm.Briefing).Routines.Any(row => row.Routine.Title == updatedTitle && !row.CanPlan && row.CanRestore));
                Invoke(await Find(routines, "Versions", context => context is RoutineRow row && row.Routine.Title == updatedTitle));
                var versions = await Prompt("Routine versions");
                Desc<RadioButton>(versions).First().IsChecked = true;
                Require(versions.IsPrimaryButtonEnabled, "Restore unavailable after choosing a version.");
                await Shot(versions, "routine-history.png");
                Accept(versions);
                await Ready(() => Required(vm.Briefing).Routines.Any(row => row.Routine.Title == routine && row.CanPlan && row.Routine.Version == 3));
                Trace("Edited, disabled and restored one routine. Existing assignments remained unchanged.");
            }

            Invoke(await Find(routines, "Use routine", context => context is RoutineRow item && item.Routine.Title == routine));
            var reuse = await Prompt(EditDraftLabel);
            Require(vm.Briefing?.State.Plan?.SourceId == id && vm.Briefing.State.Plan.Permission == "track",
                "Routine did not yield a new track-only draft.");
            await Shot(reuse, "routine-preview.png");
            reuse.Hide();
            await Ready(() => vm.Briefing.HasPlan);
            Invoke(await Find(pane, "Discard draft"));
            Accept(await Prompt("Discard draft?"));
            await Ready(() => !vm.Briefing.HasPlan);
        }

        private async Task VerifyMilestonesAsync(Expander objectives, ActivityObjective goal)
        {
            bool MatchesGoal(object context) => context is ObjectiveRow row && row.Goal.Id == goal.Id;
            objectives.IsExpanded = true;
            Invoke(await Find(objectives, "Confirm milestone", MatchesGoal));
            var staleConfirmation = await Prompt("Confirm milestone?");
            var advanced = await api.UpdateContinuityAsync(Required(vm.Briefing).State.Revision, ActivityChange.UpdateObjective(goal.Id, "advance"));
            await Task.Delay(650);
            Require(OpenDialog(frame) == staleConfirmation, "A refresh replaced the open milestone confirmation.");
            Accept(staleConfirmation);
            await Ready(() => vm.Briefing.State.Revision == advanced.Revision);
            var current = await api.GetContinuityAsync();
            Require(current.Revision == advanced.Revision &&
                current.Goals.Single(item => item.Id == goal.Id) is { Completed: 1, Status: "active", Next: "Review the checklist" },
                "A stale confirmation advanced the next milestone.");
            Trace("A second device advanced the first milestone. The stale confirmation did not advance the second.");
            await Shot(page, "milestone-conflict.png");
            Invoke(await Find(objectives, "Confirm milestone", MatchesGoal));
            Accept(await Prompt("Confirm milestone?"));
            await Ready(() => vm.Briefing.State.Goals.Any(item => item.Id == goal.Id && item.Status == "completed"));
            Trace("Saved and reused a routine, discarded it without executing, and explicitly advanced one milestone.");
        }

        private async Task VerifyCheckpointAsync(ScrollViewer pane)
        {
            pane.ChangeView(null, 0, null, true);
            await Shot(page, "briefing-desktop.png");
            window.AppWindow.Resize(new(470, 850));
            surface.RequestedTheme = ElementTheme.Light;
            await Shot(page, "briefing-compact.png");
            var markReviewed = await Find(pane, "Mark reviewed");
            var checkpoint = Required(vm.Briefing).State.AsOf;
            Require(vm.Briefing.CanMark, "A partial briefing cannot be marked reviewed.");
            Invoke(markReviewed);
            await Ready(() => vm.Briefing.State.Since == checkpoint);
            Require((await api.GetContinuityAsync()).Since == checkpoint, "Wrong review timestamp.");
            Trace("Verified the signed-in owner's explicit review checkpoint on a second read.");
        }

        private async Task RestoreSettingsAsync(string routine)
        {
            frame.Navigate(typeof(InsightsPage), new InsightsPageVisit(new(), true) { Delivery = true });
            await Until(() => frame.Content is InsightsPage { IsLoaded: true } deliveryPage &&
                deliveryPage.DataContext is InsightsViewModel { Busy: false, Settings.Assignments.Alerts: "all" });
            var insights = (InsightsPage)frame.Content;
            var button = await Find(insights, "Assignment alerts & learning");
            button.StartBringIntoView();
            await Shot(insights, "insights-delivery.png");
            Invoke(button);
            var restore = await Prompt("Assignment alerts & learning");
            Desc<ComboBox>(restore).Single().SelectedIndex = initial.Alerts switch { "all" => 2, "important" => 1, _ => 0 };
            Desc<ToggleSwitch>(restore).Single().IsOn = initial.Learning;
            Accept(restore);
            await Until(() => OpenDialog(frame) == null &&
                insights.DataContext is InsightsViewModel { Busy: false, Settings.Assignments: { } saved } &&
                saved.Alerts == initial.Alerts && saved.Learning == initial.Learning);
            var final = await api.GetContinuityAsync();
            Require(final.Alerts == initial.Alerts && final.Learning == initial.Learning && final.Routines.Any(r => r.Title == routine),
                "Restoring learning and alerts removed an explicit routine or failed to persist.");
            Trace("Restored assignment preferences from Insights. The owner retains test history, a completed objective and a reusable routine.");
        }

        // A realtime refresh can temporarily disable or replace a button after a dialog closes.
        // Resolve the enabled control just before invoking it, including the exact source on repeated cards.
        private static async Task<Button> Find(DependencyObject parent, string label, Func<object, bool>? matches = null)
        {
            Button? target = null;
            await Until(() =>
            {
                target = Desc<Button>(parent).FirstOrDefault(button =>
                    button.Content as string == label && button.IsLoaded && button.IsEnabled && button.ActualHeight > 0 &&
                    button.Visibility == Visibility.Visible && (matches == null || matches(button.DataContext)));
                return target != null;
            });
            return target!;
        }

        private async Task<ContentDialog> Prompt(string title)
        {
            await Until(() => OpenDialog(frame)?.Title as string == title);
            await Task.Delay(400);
            Trace(title);
            return OpenDialog(frame) ?? throw new InvalidOperationException(title + " unavailable. " + vm.Message);
        }

        private static void Accept(ContentDialog dialog) => Invoke(Desc<Button>(dialog).First(button => button.Name == "PrimaryButton"));

        private static void CheckErrorVisible(ContentDialog dialog, TextBox input)
        {
            var viewport = (ScrollViewer)dialog.Content;
            var error = Desc<TextBlock>(input.Parent).First(text => text.Text == AutomationProperties.GetHelpText(input));
            var y = error.TransformToVisual(viewport).TransformPoint(default).Y;
            Require(error.ActualHeight > 0 && y >= -1 && y + error.ActualHeight <= viewport.ActualHeight + 1,
                $"The invalid field's explanation was outside the visible dialog ({y}, {error.ActualHeight}, {viewport.ActualHeight}).");
        }

        private async Task Ready(Func<bool> done)
        {
            // A previous conflict message can still be visible between closing and submitting a fresh review.
            await Until(() => !vm.Busy && OpenDialog(frame) == null && done());
            Require(done(), vm.Message);
            await Task.Delay(350);
        }
    }
}
