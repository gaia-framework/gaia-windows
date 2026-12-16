using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Activity;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.ViewModels.Activity;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private async Task VerifyActivityBriefingAsync(INavigationService navigation)
    {
        var api = ServiceHost.Services.GetRequiredService<ActivityClient>();
        var initial = await api.GetContinuityAsync();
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
        frame.Navigate(typeof(ActivityPage));
        await Until(() => frame.Content is ActivityPage { IsLoaded: true });
        var page = (ActivityPage)frame.Content;
        var vm = (ActivityViewModel)page.DataContext;
        var tabs = (SelectorBar)page.FindName("Tabs");
        var pane = (ScrollViewer)page.FindName("BriefingPane");
        await Until(() => !vm.Busy && vm.SupportsBriefing);
        tabs.SelectedItem = (SelectorBarItem)page.FindName("BriefingTab");
        await Until(() => !vm.Busy && pane.Visibility == Visibility.Visible);
        await Shot(page, "briefing-initial.png");
        Require((await api.GetContinuityAsync()).Since == initial.Since, "Viewing the briefing advanced the checkpoint.");

        // A realtime refresh can temporarily disable or replace a button after a dialog closes.
        // Resolve the enabled control just before invoking it, including the exact source on repeated cards.
        async Task<Button> Find(DependencyObject parent, string label, Func<object, bool>? matches = null)
        {
            Button? target = null;
            await Until(() => (target = Desc<Button>(parent).FirstOrDefault(button =>
                button.Content as string == label && button.IsLoaded && button.IsEnabled && button.ActualHeight > 0 &&
                button.Visibility == Visibility.Visible && (matches == null || matches(button.DataContext)))) != null);
            return target!;
        }

        async Task<ContentDialog> Prompt(string title)
        {
            await Until(() => OpenDialog(frame)?.Title as string == title);
            await Task.Delay(400);
            Trace(title);
            return OpenDialog(frame) ?? throw new InvalidOperationException(title + " unavailable. " + vm.Message);
        }

        static void Accept(ContentDialog dialog) => Invoke(Desc<Button>(dialog).First(button => button.Name == "PrimaryButton"));
        async Task Ready(Func<bool> done)
        {
            // A previous conflict message can still be visible between closing and submitting a fresh review.
            await Until(() => !vm.Busy && OpenDialog(frame) == null && done());
            Require(done(), vm.Message);
            await Task.Delay(350);
        }

        var title = "Review the release checklist " + Guid.NewGuid().ToString("N")[..6];
        var routine = "Release checklist " + title[^6..];
        var objectives = (Expander)page.FindName("Objectives");
        var routines = (Expander)page.FindName("SavedRoutines");
        Invoke(await Find(pane, "Alerts & learning"));
        var settings = await Prompt("Alerts & learning");
        Desc<ComboBox>(settings).Single().SelectedIndex = 2;
        Desc<ToggleSwitch>(settings).Single().IsOn = true;
        await Shot(settings, "assignment-alerts.png");
        Accept(settings);
        await Ready(() => vm.Briefing?.State is { Learning: true, Alerts: "all" });
        Require(await api.GetContinuityAsync() is { Learning: true, Alerts: "all" }, "Settings were not saved.");

        Invoke(await Find(pane, "New objective"));
        var goalEditor = await Prompt("New objective");
        Desc<TextBox>(goalEditor).First(box => box.Header as string == "Objective").Text = title;
        Desc<TextBox>(goalEditor).First(box => box.AcceptsReturn).Text = "Read the release notes\nReview the checklist";
        Desc<CalendarDatePicker>(goalEditor).Single().Date = vm.Now.AddDays(7);
        await Shot(goalEditor, "objective.png");
        Accept(goalEditor);
        await Ready(() => vm.Briefing?.State.Goals.Any(goal => goal.Title == title && goal.TargetAt != null) == true);
        var goal = vm.Briefing!.State.Goals.First(g => g.Title == title);
        objectives.IsExpanded = true;
        bool MatchesGoal(object context) => context is ObjectiveRow row && row.Goal.Id == goal.Id;
        Invoke(await Find(objectives, "Plan next steps", MatchesGoal));
        var draft = await Prompt("Edit draft");
        Require(vm.Briefing!.State.Plan?.GoalId == goal.Id && vm.Selected == null, "A draft started work or lost its objective.");
        // Simulate another device replacing the draft while the native review dialog remains open.
        var typed = Desc<TextBox>(draft).First(box => box.AcceptsReturn);
        typed.Text = "Stale notes";
        var replaced = await api.UpdateContinuityAsync(vm.Briefing.State.Revision, ActivityChange.PlanObjective(goal.Id));
        Require(replaced.Plan != null && replaced.Plan.Id != vm.Briefing.State.Plan!.Id, "The second preview was not distinct.");
        await Task.Delay(650);
        Require(OpenDialog(frame) == draft && typed.Text == "Stale notes", "A refresh overwrote the open editor.");
        Accept(draft);
        await Ready(() => vm.Briefing?.State.Plan?.Id == replaced.Plan!.Id);
        var latest = await api.GetContinuityAsync();
        Require(vm.Selected == null && latest.Plan?.Id == replaced.Plan!.Id && latest.Revision == replaced.Revision &&
            latest.Goals.Single(item => item.Id == goal.Id).AssignmentIds.Count == 0,
            "A stale submission applied to the replacement plan.");
        await Shot(page, "draft-conflict.png");
        Invoke(await Find(pane, "Edit draft"));
        draft = await Prompt("Edit draft");
        Require(Desc<TextBox>(draft).First(box => box.AcceptsReturn).Text != "Stale notes",
            "Another plan inherited the discarded preview's edits.");
        Trace("A second device replaced the reviewed draft. Stale confirmation produced no proposal or write.");
        Desc<TextBox>(draft).First(box => box.AcceptsReturn).Text = "Review the release notes";
        await Shot(draft, "draft-review.png");
        Accept(draft);
        await Ready(() => vm.Selected?.Assignment?.Status == "proposed");
        var selected = vm.Selected!.Assignment!;
        var id = selected.SourceId;
        Require(selected.Title == title && selected.Permission == "track" && selected.ProjectId == null &&
            selected.AssistantId == null && selected.Steps is [{ Kind: "manual", Label: "Review the release notes" }],
            "Only an exact personal, manual test proposal can be started.");
        Require((await api.GetAsync(id)).Status == "proposed", "Proposal started before confirmation.");
        Require((await api.GetContinuityAsync()).Goals.Single(g => g.Id == goal.Id).AssignmentIds.Contains(id),
            "Missing link to objective.");
        await Shot(page, "proposal.png");
        Invoke(await Find(page, "Start assignment"));
        Accept(await Prompt("Start assignment"));
        await Ready(() => vm.Selected?.Item.Status != "proposed");
        if (vm.Selected!.Item.Status != "waiting")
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
        var successor = await Prompt("Edit draft");
        Require(vm.Briefing?.State.Plan is { Preserved.Count: 1 } next && next.SourceId == id,
            "A completed assignment lost its receipt during replanning.");
        await Shot(successor, "replan.png");
        successor.Hide();
        await Ready(() => vm.Briefing!.HasPlan);
        Invoke(await Find(pane, "Discard draft"));
        Accept(await Prompt("Discard draft?"));
        await Ready(() => !vm.Briefing!.HasPlan);
        Require(vm.Briefing!.State.Lessons.Any(lesson => lesson.AssignmentId == id), "No learned outcome.");
        Trace("Reviewed the exact proposal, started and confirmed one manual step, verified the receipt, replanned and discarded.");

        var outcomes = Desc<Expander>(pane).Single(item => item.Header as string == vm.Briefing!.LessonsTitle);
        outcomes.IsExpanded = true;
        Invoke(await Find(outcomes, "Open assignment", context => context is ActivityLesson lesson && lesson.AssignmentId == id));
        await Ready(() => vm.Selected?.Assignment?.SourceId == id);
        outcomes.IsExpanded = false;
        Invoke(await Find(page, "Save routine"));
        var saver = await Prompt("Save routine");
        Desc<TextBox>(saver).Single(box => box.Header as string == "Routine name").Text = routine;
        Accept(saver);
        await Ready(() => vm.Briefing!.State.Routines.Any(r => r.Title == routine));
        Require(routines.IsExpanded && !objectives.IsExpanded, "The saved routine was hidden below the objective list.");
        await Shot(page, "saved-routine.png");
        Invoke(await Find(routines, "Use routine", context => context is RoutineRow item && item.Routine.Title == routine));
        var reuse = await Prompt("Edit draft");
        Require(vm.Briefing?.State.Plan?.SourceId == id && vm.Briefing.State.Plan.Permission == "track",
            "Routine did not yield a new track-only draft.");
        await Shot(reuse, "routine-preview.png");
        reuse.Hide();
        await Ready(() => vm.Briefing!.HasPlan);
        Invoke(await Find(pane, "Discard draft"));
        Accept(await Prompt("Discard draft?"));
        await Ready(() => !vm.Briefing!.HasPlan);
        objectives.IsExpanded = true;
        Invoke(await Find(objectives, "Confirm milestone", MatchesGoal));
        var staleConfirmation = await Prompt("Confirm milestone?");
        var advanced = await api.UpdateContinuityAsync(vm.Briefing!.State.Revision, ActivityChange.UpdateObjective(goal.Id, "advance"));
        await Task.Delay(650);
        Require(OpenDialog(frame) == staleConfirmation, "A refresh replaced the open milestone confirmation.");
        Accept(staleConfirmation);
        await Ready(() => vm.Briefing!.State.Revision == advanced.Revision);
        var current = await api.GetContinuityAsync();
        Require(current.Revision == advanced.Revision &&
            current.Goals.Single(item => item.Id == goal.Id) is { Completed: 1, Status: "active", Next: "Review the checklist" },
            "A stale confirmation advanced the next milestone.");
        Trace("A second device advanced the first milestone. The stale confirmation did not advance the second.");
        await Shot(page, "milestone-conflict.png");
        Invoke(await Find(objectives, "Confirm milestone", MatchesGoal));
        Accept(await Prompt("Confirm milestone?"));
        await Ready(() => vm.Briefing!.State.Goals.Any(item => item.Id == goal.Id && item.Status == "completed"));
        Trace("Saved and reused a routine, discarded it without executing, and explicitly advanced one milestone.");
        pane.ChangeView(null, 0, null, true);
        await Shot(page, "briefing-desktop.png");
        window.AppWindow.Resize(new(470, 850));
        surface.RequestedTheme = ElementTheme.Light;
        await Shot(page, "briefing-compact.png");
        var markReviewed = await Find(pane, "Mark reviewed");
        var checkpoint = vm.Briefing!.State.AsOf;
        Require(vm.Briefing.CanMark, "A partial briefing cannot be marked reviewed.");
        Invoke(markReviewed);
        await Ready(() => vm.Briefing!.State.Since == checkpoint);
        Require((await api.GetContinuityAsync()).Since == checkpoint, "Wrong review timestamp.");
        Trace("Verified the signed-in owner's explicit review checkpoint on a second read.");

        frame.Navigate(typeof(InsightsPage), new InsightsPageVisit(new(), true) { Delivery = true });
        await Until(() => frame.Content is InsightsPage { IsLoaded: true } page &&
            page.DataContext is InsightsViewModel { Busy: false, Settings.Assignments.Alerts: "all" });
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
}
