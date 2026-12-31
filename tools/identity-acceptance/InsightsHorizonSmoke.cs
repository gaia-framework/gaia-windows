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
using Microsoft.UI.Xaml.Media;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private const string ParisZone = "Europe/Paris";

    private static async Task VerifyHorizonAsync(Window window, Frame frame, InsightsPage page,
        InsightsViewModel vm, InsightsClient client)
    {
        var pane = await OpenContinuityAsync(page, vm);
        var surface = (Grid)window.Content;
        window.AppWindow.Resize(new(1320, 1160));
        await Task.Delay(250);
        var initial = await client.GetContinuityAsync();
        Require(initial.SpokenBriefings.HasValue && vm.Continuity?.PlanningZone != null,
            "Goal planning is unavailable for this test owner.");
        await VerifyHorizonSourceAsync(pane, page, vm, surface);
        var title = "Prepare a release rehearsal " + Guid.NewGuid().ToString("N")[..6];
        string? id = null;
        try
        {
            if (initial.WorkSchedule != null)
                await VerifyWorkHoursAsync(frame, pane, vm, client);

            Invoke((Button)pane.FindName("AddGoal"));
            await Until(() => OpenDialog(frame)?.Content is InsightGoalForm);
            var form = (InsightGoalForm)OpenDialog(frame)!.Content;
            ((TextBox)form.FindName("GoalTitle")).Text = title;
            await VerifyGoalDateAsync(form, null);
            var target = DateTime.Today.AddDays(12);
            Desc<CalendarDatePicker>(form).Single().Date = new DateTimeOffset(target.AddHours(12));
            await VerifyGoalDateAsync(form, target);
            Desc<TimePicker>(form).Single().Time = TimeSpan.FromHours(15);
            Desc<TextBox>(form).First(box => box.Name == MilestoneTitleName).Text = "Prepare the framework";
            Desc<TextBox>(form).First(box => box.Name == "EstimateMinutes").Text = "480";
            Invoke(Desc<Button>(form).First(button => button.Content as string == "Add milestone"));
            await Until(() => Desc<TextBox>(form).Count(box => box.Name == MilestoneTitleName) == 2);
            Desc<TextBox>(form).Last(box => box.Name == MilestoneTitleName).Text = "Test downstream applications";
            Desc<TextBox>(form).Last(box => box.Name == "EstimateMinutes").Text = "960";
            form.UpdateLayout();
            var scroll = (ScrollViewer)form.FindName("EditorScroll");
            await Task.Delay(350);
            scroll.ChangeView(null, 0, null, true);
            await Shot(OpenDialog(frame)!, "target-date.png");
            scroll.ChangeView(null, scroll.ScrollableHeight * 0.63, null, true);
            await Shot(OpenDialog(frame)!, "estimated-work.png");
            Invoke(Desc<Button>(OpenDialog(frame)).First(button => button.Content as string == "Save goal"));
            await Until(() => !vm.Busy && OpenDialog(frame) == null && (vm.Continuity?.Goals.Any(g => g.Data.Title == title) ?? false));
            var snapshot = await client.GetContinuityAsync();
            var goal = snapshot.Goals.Single(g => g.Title == title);
            id = goal.Id;
            Require(goal.TargetAt is { } savedTarget && vm.Continuity is { PlanningZone: { } zone } &&
                TimeZoneInfo.ConvertTime(savedTarget, zone).DateTime == target.AddHours(15) &&
                goal.Steps[0].Minutes == 480 && goal.Steps[1].Minutes == 960,
                "Target and estimates did not persist.");
            var forecast = Required(snapshot.Situations).Single(s => s.Id == id).Outlook;
            Require(forecast is { Milestones.Count: 2, StartBy: not null }, "Goal lacks an estimated work window.");
            Trace("Saved target and estimates for two ordered milestones. Verified the forecast on a second read.");

            var plan = Desc<Expander>(pane).First(e => e.DataContext is InsightOutlookCard card &&
                card.Data.Milestones.Any(step => step.Label == "Test downstream applications"));
            plan.IsExpanded = true;
            await Until(() => Desc<TextBlock>(plan).Any(text => text.Text == "Test downstream applications"));
            await Task.Delay(300);
            plan.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.45 });
            await Shot(surface, "plan-dark.png");
            window.AppWindow.Resize(new(480, 900));
            surface.RequestedTheme = ElementTheme.Light;
            await Task.Delay(350);
            plan.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.2 });
            await Shot(surface, "plan-compact-light.png");
            var previous = vm.Continuity;
            ToggleChoice(Desc<CheckBox>(pane).First(box => box.DataContext is InsightStepRow row && row.Goal.Id == id));
            await Until(() => !vm.Busy && vm.Continuity != previous);
            var revised = await client.GetContinuityAsync();
            var remaining = Required(revised.Situations).Single(s => s.Id == id).Outlook;
            Require(remaining is { Milestones.Count: 1 } && remaining.StartBy > forecast.StartBy &&
                revised.Goals.Single(g => g.Id == id).TargetAt == goal.TargetAt, "Goal did not replan after checkoff.");
            Trace("Checking off the first milestone moved the latest safe start forward and preserved the target.");

            await VerifyBriefingPreferencesAsync(vm, pane, surface, client);

            if (initial.TimeZone != null)
            {
                Invoke((Button)page.FindName("SettingsButton"));
                await Until(() => !vm.Busy && vm.Settings?.TimeZone == ParisZone);
                ((ComboBox)page.FindName("CompactSettings")).SelectedItem = "Delivery and escalation";
                var preferences = (InsightPreferencesView)page.FindName("PreferencesEditor");
                await Until(() => Desc<AutoSuggestBox>(preferences).Any(box => box.Text == ParisZone));
                var search = Desc<AutoSuggestBox>(preferences).First(box => box.Text == ParisZone);
                search.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.25 });
                await Shot(surface, "delivery-zone-light.png");
                Trace("Opened Delivery settings and verified the shared time zone.");
            }
        }
        finally
        {
            await RestorePlanningSettingsAsync(client, initial, title);
        }
    }

    private static async Task RestorePlanningSettingsAsync(InsightsClient client, InsightContinuity initial, string title)
    {
        var state = await client.GetContinuityAsync();
        var temporary = state.Goals.FirstOrDefault(g => g.Title == title);
        if (temporary != null)
            state = await client.DeleteGoalAsync(state.Revision, temporary.Id);
        if (initial.WorkSchedule != null && (state.WorkSchedule == null || !initial.WorkSchedule.SequenceEqual(state.WorkSchedule) ||
            initial.TimeZone != state.TimeZone))
            state = await client.UpdateLearningAsync(state.Revision, new()
            {
                WorkSchedule = initial.WorkSchedule,
                TimeZone = initial.TimeZone
            });
        if (state.SpokenBriefings != initial.SpokenBriefings || state.BriefingLength != initial.BriefingLength)
            await client.UpdateLearningAsync(state.Revision, new()
            {
                SpokenBriefings = initial.SpokenBriefings,
                BriefingLength = initial.BriefingLength
            });
        Trace("Removed the rehearsal goal and restored working hours and spoken briefing options.");
    }

    private static async Task VerifyBriefingPreferencesAsync(InsightsViewModel vm, InsightContinuityView pane, Grid surface,
        InsightsClient client)
    {
        var continuity = vm.Continuity ?? throw new InvalidOperationException("Briefing context is missing.");
        if (continuity.Evaluation is { } report)
        {
            var feedback = Desc<TextBlock>(pane).First(text => text.Text == report.Label);
            feedback.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.1 });
            await Shot(surface, "feedback.png");
            Trace("Rendered the live feedback summary.");
        }

        var choice = (ComboBox)pane.FindName("BriefingChoice");
        var save = (Button)pane.FindName("SaveBriefing");
        if (vm.Continuity?.Briefings?.CanEnable ?? false)
        {
            var previous = vm.Continuity;
            choice.SelectedIndex = choice.SelectedIndex == 2 ? 1 : 2;
            await Until(() => save.IsEnabled);
            choice.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5 });
            await Shot(surface, "briefings.png");
            Invoke(save);
            await Until(() => !vm.Busy && vm.Continuity != previous);
            var updated = await client.GetContinuityAsync();
            Require((updated.SpokenBriefings ?? false) && updated.BriefingLength == (choice.SelectedIndex == 2 ? "detailed" : "brief"),
                "Spoken briefing settings were not saved.");
            Trace("Verified a spoken briefing preference through WinUI and the SDK.");
        }
    }

    private static async Task VerifyWorkHoursAsync(Frame frame, InsightContinuityView pane, InsightsViewModel vm, InsightsClient client)
    {
        var before = Required(vm.Continuity);
        Invoke((Button)pane.FindName("EditHours"));
        await Until(() => OpenDialog(frame)?.Content is InsightWorkHoursForm);
        var prompt = OpenDialog(frame)!;
        var form = (InsightWorkHoursForm)prompt.Content;
        var editor = (InsightWorkHoursEditor)form.DataContext;
        editor.RestoreDefaults();
        if (editor.ZoneEditor != null)
            await VerifyZonePickerAsync(form, prompt, editor.ZoneEditor);
        await Until(() => Desc<CheckBox>(form).Count() == 7);
        var sunday = editor.Days[6];
        ToggleChoice(Desc<CheckBox>(form).Single(box => box.DataContext == sunday));
        await Until(() => sunday.Enabled);
        Button? AcceptPicker() => VisualTreeHelper.GetOpenPopupsForXamlRoot(frame.XamlRoot)
            .SelectMany(popup => Desc<Button>(popup.Child)).FirstOrDefault(button => button.Name == "AcceptButton");
        Invoke(Desc<Button>(form).Single(button => button.DataContext == sunday && button.Tag as string == "start"));
        await Until(() => AcceptPicker() != null);
        Invoke(AcceptPicker()!);
        await Until(() => AcceptPicker() == null);
        sunday.Start = TimeSpan.FromHours(22);
        sunday.End = TimeSpan.FromHours(10);
        await Until(() => !prompt.IsPrimaryButtonEnabled && editor.Error != null);
        await Shot(prompt, "hours-overlap.png");
        var copy = (HyperlinkButton)form.FindName("CopyHours");
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(copy).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => !copy.IsEnabled && editor.Error == null && sunday.Start == editor.Days[0].Start &&
            sunday.End == editor.Days[0].End);
        Require(!editor.Days[5].Enabled && (await client.GetContinuityAsync()).Revision == before.Revision,
            "Copy must leave Saturday disabled and the saved week unchanged.");
        Trace("Copied Monday to selected days, cleared the overlap and verified no automatic save.");
        sunday.Start = TimeSpan.FromHours(22);
        sunday.End = TimeSpan.FromMinutes(495);
        await Until(() => prompt.IsPrimaryButtonEnabled);
        await Shot(prompt, "working-hours.png");
        Invoke(Desc<Button>(prompt).First(button => button.Content as string == "Save hours"));
        await Until(() => OpenDialog(frame) == null && !vm.Busy && vm.Continuity != before);
        var saved = await client.GetContinuityAsync();
        Require((saved.WorkSchedule?.Any(day => day == new InsightWorkday(7, "22:00", "08:15")) ?? false) &&
            Required(vm.Continuity).PlanningZone?.Id == (editor.ZoneEditor?.Zone?.Id ?? before.PlanningZone?.Id),
            "Weekly schedule did not persist.");
        if (editor.ZoneEditor != null)
        {
            var prefs = await client.GetPreferencesAsync();
            Require(prefs.TimeZone == saved.TimeZone && prefs.TimeZone == ParisZone,
                "Continuity and saved delivery settings disagree on the time zone.");
            Trace("Verified one zone for the overnight schedule, goal forecasts and delivery settings.");
        }
        Trace("Rejected Sunday overlap, saved overnight working hours and verified them on a second read.");
    }

    private static async Task VerifyZonePickerAsync(InsightWorkHoursForm form, ContentDialog prompt, InsightTimeZoneEditor editor)
    {
        var picker = (InsightTimeZonePicker)form.FindName("ZonePicker");
        var search = (AutoSuggestBox)picker.FindName("ZoneSearch");
        search.Text = "+05:30";
        await Until(() => !prompt.IsPrimaryButtonEnabled && editor.Error != "");
        await Shot(prompt, "zone-invalid.png");
        var local = (HyperlinkButton)picker.FindName("DeviceZone");
        if (local.IsEnabled)
        {
            ((IInvokeProvider)new HyperlinkButtonAutomationPeer(local).GetPattern(PatternInterface.Invoke)).Invoke();
            await Until(() => editor.DeviceNote == "" && search.Text == editor.Zone?.Id);
        }

        search.Text = ParisZone;
        await Until(() => editor.Zone?.Id == ParisZone && prompt.IsPrimaryButtonEnabled);
        Trace("Rejected a raw offset, checked the device zone and selected Europe/Paris.");
    }

    private static async Task VerifyHorizonSourceAsync(InsightContinuityView pane, InsightsPage page, InsightsViewModel vm, Grid surface)
    {
        var plan = Desc<Expander>(pane).FirstOrDefault(e => e.DataContext is InsightOutlookCard { HasSources: true });
        if (plan == null)
            return;

        plan.IsExpanded = true;
        await Until(() => Desc<HyperlinkButton>(plan).Any(button => button.DataContext is InsightRelatedItem));
        var open = Desc<HyperlinkButton>(plan).First(button => button.DataContext is InsightRelatedItem);
        var item = (InsightRelatedItem)open.DataContext;
        await Task.Delay(300);
        ((ScrollViewer)pane.FindName("Scroll")).ChangeView(null, 0, null, true);
        await Shot(surface, "plan-evidence.png");
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(open).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => !vm.Busy && vm.Selected?.Data.Id == item.Id);
        Invoke((Button)page.FindName("CloseItem"));
        await Until(() => vm.Selected == null && !vm.Busy);
        plan.IsExpanded = false;
        Trace("The plan evidence link opened its verified insight and returned to the same scope.");
    }
}
