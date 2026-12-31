#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private const string MilestoneTitleName = "MilestoneTitle";

    private static void ToggleChoice(CheckBox checkBox) =>
        ((IToggleProvider)new CheckBoxAutomationPeer(checkBox).GetPattern(PatternInterface.Toggle)).Toggle();

    private static async Task VerifyContinuityExampleAsync(Frame frame, Grid surface)
    {
        var page = (InsightsPage)frame.Content;
        var vm = (InsightsViewModel)page.DataContext;
        await Until(() => !vm.Busy && vm.CanUseContinuity);
        var pane = await OpenContinuityAsync(page, vm);
        await Shot(surface, "synthetic-release-tracking.png");
        var scroll = (ScrollViewer)pane.FindName("Scroll");
        scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
        await Shot(surface, "synthetic-learning-summary.png");
        await ReviewRankingAsync(vm, pane);
        scroll.ChangeView(null, 0, null, true);
        await Until(() => Desc<CheckBox>(pane).Count(box => box.DataContext is InsightStepRow) == 7);
        Require(Desc<CheckBox>(pane).Count(box => box.DataContext is InsightStepRow { Automatic: true } &&
            box.Visibility == Visibility.Visible && !box.IsEnabled) == 4,
            "Automatic verification allowed manual progress.");
        Require(Desc<CheckBox>(pane).Count(box => box.DataContext is InsightStepRow { Inactive: true } &&
            box.Visibility == Visibility.Collapsed) == 2, "Stopped tracking appeared as unchecked progress.");
        Invoke((Button)pane.FindName("AddGoal"));
        await Until(() => OpenDialog(frame)?.Content is InsightGoalForm);
        var editor = OpenDialog(frame)!;
        var form = (InsightGoalForm)editor.Content;
        // The dialog can have content before the milestone template has been realized.
        await Until(() => form.IsLoaded && Desc<TextBox>(form).Any(box => box.Name == MilestoneTitleName));
        Desc<TextBox>(form).First(box => box.Name == MilestoneTitleName).Text = "npm @scope/pkg@1.2.3";
        var editorScroll = (ScrollViewer)form.FindName("EditorScroll");
        form.UpdateLayout();
        editorScroll.ChangeView(null, editorScroll.ScrollableHeight, null, true);
        await Shot(editor, "synthetic-goal-prerequisites.png");
        editor.Hide();
        await Until(() => OpenDialog(frame) == null);
        Trace("Inactive trackers hid progress. The editor disclosed release permissions and npm access before saving.");
        var link = Desc<HyperlinkButton>(pane).First(button => button.DataContext is InsightRelatedItem);
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(link).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => !vm.Busy && vm.Selected?.Data.Id == "observation");
        Require(vm.Selected?.Investigation.Length > 0, "Missing the background investigation.");
        await Shot(surface, "synthetic-grouped-investigation.png");
        Trace("Synthetic grouped link opened the verified detail. Automatic checks stayed read-only.");
    }

    private static async Task<InsightContinuityView> OpenContinuityAsync(InsightsPage page, InsightsViewModel vm)
    {
        Require(vm.CanUseContinuity, "Expected an active continuity-capable deployment.");
        var tabs = (SelectorBar)page.FindName("Tabs");
        tabs.SelectedItem = tabs.Items[(int)InsightTab.Continuity];
        await Until(() => vm.Tab == InsightTab.Continuity && !vm.Busy);
        var pane = (InsightContinuityView)page.FindName("ContinuityPane");
        Require(vm.Continuity != null && pane.Visibility == Visibility.Visible, "Unable to open Goals & learning.");
        await Until(() => Desc<CheckBox>(pane).Count(box => box.DataContext is InsightLearningChoice) == 4);
        return pane;
    }

    private static async Task VerifyGoalDateAsync(InsightGoalForm form, DateTime? day)
    {
        await Until(() => form.IsLoaded);
        var picker = Desc<CalendarDatePicker>(form).Single();
        var clear = Desc<Button>(form).Single(button => button.Content as string == "Clear");
        var time = Desc<TimePicker>(form).Single();
        await Until(() => form.Editor.TargetDate?.Date == day && picker.Date?.LocalDateTime.Date == day);
        Require(clear.IsEnabled == day.HasValue &&
            time.Visibility == (day.HasValue ? Visibility.Visible : Visibility.Collapsed),
            "Clear and the time picker must follow the optional target date.");
    }

    private static async Task VerifyContinuityAsync(Window window, Frame frame, InsightsPage page,
        InsightsViewModel vm, InsightsClient client)
    {
        var surface = (Grid)frame.Parent;
        var pane = await OpenContinuityAsync(page, vm);
        var before = await client.GetContinuityAsync();
        const string title = "Prepare the observatory report";
        Require(before.Goals.All(goal => goal.Title != title), "Use a fresh account without this synthetic goal.");

        async Task ApplyChoiceAsync()
        {
            var old = vm.Continuity;
            ToggleChoice(Desc<CheckBox>(pane).Single(box => box.DataContext is InsightLearningChoice { Change.SmartCatchUp: not null }));
            await Until(() => !vm.Busy && vm.Continuity != old);
            Require(vm.Continuity != null, "Learning option update failed.");
        }

        async Task<InsightGoalForm> ShowEditorAsync(Button button)
        {
            Invoke(button);
            await Until(() => OpenDialog(frame)?.Content is InsightGoalForm);
            return (InsightGoalForm)OpenDialog(frame)!.Content;
        }

        async Task SaveEditorAsync()
        {
            var editing = vm.Continuity;
            Invoke(Desc<Button>(OpenDialog(frame)).First(button => button.Content as string == "Save goal"));
            await Until(() => !vm.Busy && OpenDialog(frame) == null && vm.Continuity != editing);
            Trace($"Goal save returned {vm.Continuity?.Goals.Count} goals at revision {vm.Continuity?.Revision}. {vm.Message}");
            Require(vm.Continuity != null && vm.Continuity.Goals.Any(row => row.Data.Title == title), "Saving the goal failed.");
        }

        try
        {
            if (!before.SmartCatchUp)
                await ApplyChoiceAsync();
            Require((await client.GetContinuityAsync()).SmartCatchUp, "Could not enable Smart catch up.");
            Trace("Confirmed Smart catch up and the current destination through the SDK.");
            if (vm.Continuity?.Groups.Any(group => group.Links.Count > 0) ?? false)
            {
                var link = Desc<HyperlinkButton>(pane).First(button => button.DataContext is InsightRelatedItem);
                ((IInvokeProvider)new HyperlinkButtonAutomationPeer(link).GetPattern(PatternInterface.Invoke)).Invoke();
                await Until(() => !vm.Busy && vm.Selected != null);
                Require(vm.Selected!.Data.Id == ((InsightRelatedItem)link.DataContext).Id, "Unexpected group destination.");
                await Shot(surface, "grouped-update-detail.png");
                Invoke((Button)page.FindName("CloseItem"));
                await Until(() => vm.Selected == null && !vm.Busy);
                Trace("Opened the current grouped update in its original scope and returned to Goals & learning.");
            }

            var form = await ShowEditorAsync((Button)pane.FindName("AddGoal"));
            await FillReportGoalAsync(form, title, frame);
            await SaveEditorAsync();
            var goal = (await client.GetContinuityAsync()).Goals.Single(goal => goal.Title == title);
            Require(goal.TargetAt == null, "An empty date saved an unexpected target.");
            Require(goal.Steps.Count == 2, "Expected two new milestones.");
            Trace("Created an ordinary goal and two manual milestones.");

            var old = vm.Continuity;
            ToggleChoice(Desc<CheckBox>(pane).First(box => box.DataContext is InsightStepRow row && row.Goal.Id == goal.Id));
            await Until(() => !vm.Busy && vm.Continuity != old);
            Require((await client.GetContinuityAsync()).Goals.Single(entry => entry.Id == goal.Id).Steps[0].Done,
                "Manual milestone did not persist.");
            await Shot(surface, "goals-and-learning.png");
            Trace("Verified the checked milestone on a second SDK read.");
            window.AppWindow.Resize(new(465, 870));
            surface.RequestedTheme = ElementTheme.Light;
            await Shot(surface, "compact-goals.png");
            var compact = (ComboBox)page.FindName("CompactTabs");
            Require(compact.Visibility == Visibility.Visible && compact.SelectedIndex == (int)InsightTab.Continuity,
                "Compact view lost the selected destination.");
            var edit = Desc<Button>(pane).First(button => button.Content as string == "Edit goal" &&
                button.DataContext is InsightGoalCard row && row.Data.Id == goal.Id);
            form = await ShowEditorAsync(edit);
            if (form.Editor.CanPlan)
                await VerifyGoalDateAsync(form, null);

            ((ComboBox)form.FindName("GoalState")).SelectedIndex = 1;
            await SaveEditorAsync();
            var paused = (await client.GetContinuityAsync()).Goals.Single(entry => entry.Id == goal.Id);
            Require(paused.State == "paused" && paused.Steps[0].Done, "Editing reset the goal.");
            Trace("Paused the goal from a compact window without losing progress.");

            form = await ShowEditorAsync(Desc<Button>(pane).First(button => button.Content as string == "Edit goal" &&
                button.DataContext is InsightGoalCard row && row.Data.Id == goal.Id));
            ((ComboBox)form.FindName("GoalState")).SelectedIndex = 2;
            await SaveEditorAsync();
            Require((await client.GetContinuityAsync()).Goals.Single(entry => entry.Id == goal.Id).State == "completed",
                "Completing a goal failed.");
            Trace("Completed the goal from the same compact window.");

            await VerifyGoalDeletionAsync(pane, frame, vm, client, goal.Id);
            if (!before.SmartCatchUp)
                await ApplyChoiceAsync();
            Trace("Deleted the synthetic goal and restored the original learning choice.");
        }
        finally
        {
            await RestoreContinuityAsync(client, title, before.SmartCatchUp);
        }
    }

    private static async Task FillReportGoalAsync(InsightGoalForm form, string title, Frame frame)
    {
        if (form.Editor.CanPlan)
        {
            await VerifyGoalDateAsync(form, null);
            var target = DateTime.Today.AddDays(7);
            Desc<CalendarDatePicker>(form).Single().Date = new DateTimeOffset(target.AddHours(12));
            await VerifyGoalDateAsync(form, target);
            Invoke(Desc<Button>(form).Single(button => button.Content as string == "Clear"));
            await VerifyGoalDateAsync(form, null);
            Trace("Verified the empty target date, selected a day and cleared it.");
        }

        ((TextBox)form.FindName("GoalTitle")).Text = title;
        Desc<TextBox>(form).First(box => box.DataContext is InsightStepEditor).Text = "Verify the data";
        Invoke(Desc<Button>(form).First(button => button.Content as string == "Add milestone"));
        await Until(() => Desc<TextBox>(form).Count(box => box.Name == MilestoneTitleName) == 2);
        Desc<TextBox>(form).Last(box => box.Name == MilestoneTitleName).Text = "Share the report";
        await Shot(OpenDialog(frame)!, "goal-editor.png");
    }

    private static async Task RestoreContinuityAsync(InsightsClient client, string title, bool smartCatchUp)
    {
        var latest = await client.GetContinuityAsync();
        if (latest.Goals.FirstOrDefault(goal => goal.Title == title) is { } testGoal)
            latest = await client.DeleteGoalAsync(latest.Revision, testGoal.Id);
        if (latest.SmartCatchUp != smartCatchUp)
            await client.UpdateLearningAsync(latest.Revision, new(SmartCatchUp: smartCatchUp));
    }

    private static async Task VerifyGoalDeletionAsync(InsightContinuityView pane, Frame frame, InsightsViewModel vm,
        InsightsClient client, string goalId)
    {
        Invoke(Desc<Button>(pane).First(button => button.Content as string == "Delete" &&
            button.DataContext is InsightGoalCard row && row.Data.Id == goalId));
        await Until(() => OpenDialog(frame)?.PrimaryButtonText == "Delete");
        var deleting = vm.Continuity;
        Invoke(Desc<Button>(OpenDialog(frame)).First(button => button.Content as string == "Delete"));
        await Until(() => !vm.Busy && OpenDialog(frame) == null && vm.Continuity != deleting);
        Require((await client.GetContinuityAsync()).Goals.All(entry => entry.Id != goalId), "Goal deletion failed.");
    }
}
