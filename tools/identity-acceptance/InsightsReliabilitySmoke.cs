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
    private const string UsefulRating = "useful";

    private static async Task VerifyRankingAsync(InsightsPage page, InsightsViewModel vm,
        InsightsClient client, InsightPreferences saved)
    {
        Require(saved.Reliability is { LearnOutcomes: false } && !saved.Personalize &&
            !saved.Voice && !saved.Toast && !saved.Push, "Use an isolated owner with optional learning and delivery off.");
        var items = vm.Rows.Where(row => row.Data.Kind == "commitment").Take(2).ToList();
        Require(items.Count == 2, "Expected two active Personal commitments.");
        var enabled = await client.SavePreferencesAsync(saved with
        {
            Personalize = true,
            Reliability = saved.Reliability with { LearnOutcomes = true }
        });
        try
        {
            foreach (var item in items)
            {
                var current = await client.GetAsync(item.Data.Id);
                var rated = await client.RespondAsync(current.Id, current.Revision, UsefulRating);
                Require(rated.Delivery?.Outcome == UsefulRating, "The server did not record this rating.");
            }

            var pane = await OpenContinuityAsync(page, vm);
            await ReviewRankingAsync(vm, pane);
            var currentSettings = await client.GetPreferencesAsync();
            Require(currentSettings.Revision == enabled.Revision + 3 && !currentSettings.Toast && !currentSettings.Voice &&
                !currentSettings.Push && saved.Sources.ToHashSet().SetEquals(currentSettings.Sources),
                "Ranking decisions changed permissions.");
        }
        finally
        {
            var current = await client.GetPreferencesAsync();
            if (current.Revision >= enabled.Revision && current.Revision <= enabled.Revision + 3)
                await client.SavePreferencesAsync(saved with { Revision = current.Revision });
        }
    }

    private static async Task ReviewRankingAsync(InsightsViewModel vm, InsightContinuityView pane)
    {
        var scroll = (ScrollViewer)pane.FindName("Scroll");
        foreach (var action in new[] { "Apply", "Restore ranking", "Dismiss" })
        {
            var revision = Required(vm.Continuity).Revision;
            await Until(() => Desc<Button>(pane).Any(button =>
                button.DataContext is InsightSuggestionCard && button.Content as string == action));
            var choices = Desc<Button>(pane).Where(button =>
                button.DataContext is InsightSuggestionCard && button.Visibility == Visibility.Visible).ToList();
            var choice = choices.Single(button => button.Content as string == action);
            if (action == "Restore ranking")
            {
                Require(choices.Count == 1, "An accepted ranking cannot be dismissed.");
                scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
                await Shot(pane.XamlRoot.Content, "restore-ranking.png");
            }
            Invoke(choice);
            await Until(() => !vm.Busy && vm.Continuity?.Revision == revision + 1);
        }
        Require(!(vm.Continuity?.HasSuggestions ?? true), "Expected reviewed suggestions to be removed.");
        Trace("Applied, restored and dismissed ranking changes using the displayed revision without new permissions.");
    }

    private static async Task VerifyReliabilityAsync(Window window, Frame frame, InsightsPage page,
        InsightsViewModel vm, InsightsClient client, InsightPreferences saved)
    {
        Require(saved.Reliability is { AutoReminders: false, LearnOutcomes: false } && saved.Enabled &&
            !saved.Voice && !saved.Push && !saved.Toast && saved.DailyLimit >= 1 && !saved.Personalize,
            "Use a disposable enabled test owner with no delivery or learning grants.");
        ArgumentNullException.ThrowIfNull(saved.Reliability);
        var candidate = vm.Rows.First(row => row.CanProtect);
        await Shot(page, "inbox.png");
        Invoke((Button)page.FindName("SettingsButton"));
        await Until(() => vm.Settings?.Reliability != null && !vm.Busy);
        var draft = Required(vm.Settings);
        var tabs = (ListView)page.FindName("SettingsTabs");
        var compact = (ComboBox)page.FindName("CompactSettings");
        var editor = (InsightPreferencesView)page.FindName("PreferencesEditor");
        Require(tabs.Items.Count == 9, "Expected all settings groups.");
        await Shot(page, "general.png");

        tabs.SelectedItem = "Priorities and interests";
        ((TextBox)editor.FindName("PriorityList")).Text = "Release blockers\r\nDeadlines";
        ToggleChoice((CheckBox)editor.FindName("Planning"));
        if (!saved.Reliability.PredictiveAlerts.GetValueOrDefault(true))
        {
            var predict = (CheckBox)editor.FindName("PredictiveAlerts");
            await Until(() => predict.IsEnabled && predict.ActualHeight > 0);
            ToggleChoice(predict);
        }
        ((NumberBox)editor.FindName("Travel")).Value = 12;
        ((NumberBox)editor.FindName("Effort")).Value = 45;
        await Shot(page, "priorities.png");
        tabs.SelectedItem = "Important alerts";
        var topics = (StackPanel)editor.FindName("Important");
        await Until(() => Desc<CheckBox>(topics).Any(box => box.DataContext is InsightOption { Id: "dependency" } && box.ActualHeight > 0));
        var topic = Desc<CheckBox>(topics)
            .Single(box => box.DataContext is InsightOption { Id: "dependency" });
        ToggleChoice(topic);
        await Shot(page, "critical-topics.png");
        tabs.SelectedItem = "Delivery and escalation";
        ((NumberBox)editor.FindName("Reserve")).Value = 1;
        ((NumberBox)editor.FindName("RetryLimit")).Value = 2;
        ((NumberBox)editor.FindName("RetryMinutes")).Value = 15;
        await Shot(page, "delivery.png");
        var scroll = (ScrollViewer)page.FindName("SettingsScroll");
        scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
        await Shot(page, "follow-ups.png");
        tabs.SelectedItem = "Availability and interruptions";
        ToggleChoice((CheckBox)editor.FindName("CriticalQuiet"));
        await Shot(page, "availability.png");
        tabs.SelectedItem = "Learning and reflections";
        ToggleChoice((CheckBox)editor.FindName("Personalize"));
        await Until(() => ((CheckBox)editor.FindName("LearnOutcomes")).IsEnabled);
        ToggleChoice((CheckBox)editor.FindName("LearnOutcomes"));
        if (!(saved.Reliability.LearnBehavior ?? true))
        {
            var behavior = (CheckBox)editor.FindName("LearnBehavior");
            await Until(() => behavior.IsEnabled && behavior.ActualHeight > 0);
            ToggleChoice(behavior);
        }
        await Shot(page, "learning.png");
        window.AppWindow.Resize(new(465, 790));
        ((Grid)frame.Parent).RequestedTheme = ElementTheme.Light;
        await Until(() => compact.Visibility == Visibility.Visible);
        compact.SelectedItem = "Standing permissions";
        await Shot(page, "compact-standing.png");
        var automatic = (CheckBox)editor.FindName("AutoReminders");
        Require(automatic.IsEnabled, "The test owner must have activity and learned memory.");
        ToggleChoice(automatic);
        Invoke((Button)page.FindName("SaveSettings"));
        await Until(() => OpenDialog(frame)?.PrimaryButtonText == "Allow and save");
        Require(OpenDialog(frame)!.DefaultButton == ContentDialogButton.Close, "Standing permission must require explicit confirmation.");
        OpenDialog(frame)!.Hide();
        await Until(() => OpenDialog(frame) == null);
        Require((await client.GetPreferencesAsync()).Revision == saved.Revision, "Cancel must preserve settings.");
        ToggleChoice(automatic);
        compact.SelectedItem = "Background activity and diagnostics";
        await Shot(page, "compact-diagnostics.png");
        compact.SelectedItem = "Priorities and interests";
        await Shot(page, "compact-priorities.png");
        Require(draft.ToRequest().Reliability is { AutoReminders: false, LearnOutcomes: true, Planning: true },
            "Unexpected pending permissions.");
        Invoke((Button)page.FindName("SaveSettings"));
        await Until(() => !vm.Busy && (!ReferenceEquals(vm.Settings, draft) || vm.Message.Length > 0));
        var updated = await client.GetPreferencesAsync();
        try
        {
            Require(updated.Reliability is { Priorities: ["Release blockers", "Deadlines"], Planning: true,
                EffortMinutes: 45, TravelMinutes: 12, CriticalCategories: ["dependency"], CriticalQuiet: true,
                AutoReminders: false, RetryMinutes: 15, RetryLimit: 2, Reserve: 1, LearnOutcomes: true } &&
                updated.Reliability.LearnBehavior == (saved.Reliability.LearnBehavior.HasValue ? true : (bool?)null) &&
                updated.Reliability.PredictiveAlerts == (saved.Reliability.PredictiveAlerts.HasValue ? true : (bool?)null) &&
                !updated.Toast && !updated.Push && !updated.Voice && saved.Sources.ToHashSet().SetEquals(updated.Sources),
                "Live preference mismatch: " + vm.Message);
            Trace("All nine native sections available. A cancelled standing grant did not persist. Saved policy reloaded with source and channel permissions unchanged.");
            Invoke(Desc<Button>(page).First(button => button.Content as string == "Cancel"));
            await Until(() => !vm.Busy && vm.Tab == InsightTab.Inbox);
            await Shot(page, "compact-inbox.png");
            await VerifyDeliveryAsync(window, frame, page, vm, candidate.Data.Id);
        }
        finally
        {
            var current = await client.GetPreferencesAsync();
            if (current.Revision == updated.Revision && current.Revision != saved.Revision)
                await client.SavePreferencesAsync(saved with { Revision = current.Revision });
        }
    }

    private static async Task VerifyDeliveryAsync(Window window, Frame frame, InsightsPage page, InsightsViewModel vm, string id)
    {
        var inbox = (ListView)page.FindName("Inbox");
        var index = vm.Rows.ToList().FindIndex(row => row.Data.Id == id);
        Require(index >= 0, "Expected an eligible Personal deadline.");
        inbox.ScrollIntoView(vm.Rows[index], ScrollIntoViewAlignment.Leading);
        await Until(() => inbox.ContainerFromIndex(index) is ListViewItem { ActualHeight: > 0 } row &&
            row.TransformToVisual(inbox).TransformPoint(default).Y + row.ActualHeight <= inbox.ActualHeight + 1);
        await Shot(page, "compact-deadline.png");
        var item = (ListViewItem)inbox.ContainerFromIndex(index);
        ((IInvokeProvider)new ListViewItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => !vm.Busy && vm.Selected?.Data.Id == id);
        Require(vm.Selected is { CanRate: true, CanProtect: true, Data.Priority: "important" }, "Delivery actions unavailable.");
        await Shot(page, "compact-details.png");
        VerifyDetailHeader(page);
        window.AppWindow.Resize(new(1310, 920));
        await Until(() => ((Grid)page.FindName("InboxPanel")).Visibility == Visibility.Visible);
        await Shot(page, "details.png");
        VerifyDetailHeader(page);
        Invoke((Button)page.FindName("ProtectAlert"));
        await Until(() => OpenDialog(frame)?.PrimaryButtonText == "Protect commitment");
        Invoke(Desc<Button>(OpenDialog(frame)).First(button => button.Content as string == "Protect commitment"));
        await Until(() => !vm.Busy && (vm.Selected?.CanUnprotect ?? false));
        Require(vm.Selected.Data.Priority == "critical", "Expected critical priority after opting in.");
        var history = (Expander)page.FindName("DeliveryEvents");
        history.IsExpanded = true;
        await Shot(page, "protected-alert.png");
        await vm.RespondAsync(vm.Selected, UsefulRating, default);
        Require(vm.Selected?.Data.Delivery?.Outcome == UsefulRating, "Expected explicit outcome.");
        Invoke((Button)page.FindName("UnprotectAlert"));
        await Until(() => !vm.Busy && (vm.Selected?.CanProtect ?? false));
        Invoke((Button)page.FindName("AcknowledgeAlert"));
        await Until(() => !vm.Busy && (vm.Selected?.Data.Delivery?.Acknowledged ?? false));
        ((Grid)frame.Parent).RequestedTheme = ElementTheme.Dark;
        await Shot(page, "acknowledged.png");
        Trace("Live item protected and unprotected. Explicit feedback and acknowledgement round-tripped with delivery history.");
    }

    private static void VerifyDetailHeader(InsightsPage page)
    {
        var status = (ContentControl)page.FindName("DetailStatus");
        var close = (Button)page.FindName("CloseItem");
        var closeLeft = close.TransformToVisual(status).TransformPoint(default).X;
        Require(status.ActualWidth > 0 && close.ActualWidth > 0 && closeLeft >= status.ActualWidth,
            "The close control must stay clear of priority and status text.");
    }
}
