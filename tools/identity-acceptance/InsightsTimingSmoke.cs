#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;
using GaiaDesktop.WinUI.Views.Pages;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Acceptance;

internal sealed partial class IdentityPageSmoke
{
    private static async Task VerifyTimingAsync(InsightsPage page, InsightsViewModel vm,
        InsightsClient client, InsightPreferences saved)
    {
        Require(saved.Reliability is { LearnBehavior: false } && !saved.Personalize &&
            !saved.Toast && !saved.Push && !saved.Voice && saved.BriefingTime == null,
            "Use an isolated owner with optional learning and delivery off.");
        var items = vm.Rows.Where(row => row.Data.Kind == "commitment" &&
            row.Data.Evidence is [{ Source: "memory" }, ..]).Take(3).ToList();
        Require(items.Count == 3, "Expected three active Personal commitments from saved memory.");
        var enabled = await client.SavePreferencesAsync(saved with
        {
            Personalize = true,
            Reliability = saved.Reliability with { LearnBehavior = true }
        });
        try
        {
            foreach (var item in items)
            {
                var current = await client.GetAsync(item.Data.Id);
                await client.FeedbackAsync(current.Id, current.Revision, "snooze", DateTimeOffset.UtcNow.AddHours(1));
            }

            var pane = await OpenContinuityAsync(page, vm);
            Require(Required(vm.Continuity).Signals.Count(signal => signal.Reason == "You snoozed this update") == 3,
                "Expected three distinct, readable snooze signals.");
            await OpenAdviceAsync(page, pane, vm);
            Require((await client.GetPreferencesAsync()).Revision == enabled.Revision,
                "Opening channel advice must not write any settings.");
            var scheduled = await client.SavePreferencesAsync(enabled with { BriefingTime = "08:30" });
            Invoke((Button)page.FindName("ReloadButton"));
            await Until(() => !vm.Busy && vm.Continuity?.Revision == scheduled.Revision);
            foreach (var action in new[] { "Hold for briefing", "Restore normal timing", "Dismiss" })
            {
                var revision = vm.Continuity.Revision;
                var button = await AdviceButtonAsync(pane, action);
                Require(button.DataContext is InsightSuggestionCard { Data.Effect: "briefing" },
                    "Expected a briefing preference.");
                if (action != "Dismiss")
                    await CaptureAdviceAsync(pane, action == "Hold for briefing" ? "hold.png" : "undo.png");

                Invoke(button);
                await Until(() => !vm.Busy && vm.Continuity?.Revision == revision + 1);
            }

            Require(!(vm.Continuity?.HasSuggestions ?? true), "Dismissed advice is still visible.");
            var final = await client.GetPreferencesAsync();
            Require(final.Revision == scheduled.Revision + 3 && !final.Toast && !final.Push && !final.Voice &&
                final.BriefingTime == "08:30" && saved.Sources.ToHashSet().SetEquals(final.Sources),
                "The timing decision changed permissions or delivery channels.");
            await vm.ForgetSignalsAsync(vm.Continuity, vm.Continuity.Signals[0], default);
            Require(vm.Continuity.Signals.Count == 2, "One signal was not forgotten.");
            await vm.ForgetSignalsAsync(vm.Continuity, null, default);
            Require(!vm.Continuity.HasSignals, "Signals were not cleared for this destination.");
            await CaptureAdviceAsync(pane, "empty.png");
            Trace("Opened delivery advice without granting access. Applied, restored and dismissed a scoped briefing rule. Forgot one signal and reset the rest.");
        }
        finally
        {
            var current = await client.GetPreferencesAsync();
            if (current.Revision >= enabled.Revision && current.Revision <= enabled.Revision + 6)
                await client.SavePreferencesAsync(saved with { Revision = current.Revision });
        }
    }

    private static async Task<Button> AdviceButtonAsync(InsightContinuityView pane, string label)
    {
        Button? Find() => Desc<Button>(pane).FirstOrDefault(button =>
            button.DataContext is InsightSuggestionCard && button.Content as string == label && button.IsEnabled);

        await Until(() => Find() != null);
        return Find()!;
    }

    private static async Task CaptureAdviceAsync(InsightContinuityView pane, string name)
    {
        var scroll = (ScrollViewer)pane.FindName("Scroll");
        pane.UpdateLayout();
        scroll.ChangeView(null, 0, null, true);
        await Shot(pane.XamlRoot.Content, name);
    }

    private static async Task OpenAdviceAsync(InsightsPage page, InsightContinuityView pane, InsightsViewModel vm)
    {
        var review = await AdviceButtonAsync(pane, "Review delivery settings");
        Require(review.DataContext is InsightSuggestionCard { CanApply: false, ReviewChannels: true },
            "Channel advice cannot be applied directly.");
        await CaptureAdviceAsync(pane, "advice.png");
        var window = Required(App.MainWindow).AppWindow;
        var size = window.Size;
        window.Resize(new(460, 900));
        await Until(() => page.ActualWidth < 500);
        await CaptureAdviceAsync(pane, "compact-advice.png");
        window.Resize(size);
        await Until(() => page.ActualWidth > 850);
        Invoke(review);
        await Until(() => !vm.Busy && vm.Tab == InsightTab.Settings &&
            ((ListView)page.FindName("SettingsTabs")).SelectedItem as string == "Delivery and escalation");
        await Shot(page, "review-delivery.png");
        Invoke(Desc<Button>(page).First(button => button.Content as string == "Cancel"));
        await Until(() => !vm.Busy && vm.Tab == InsightTab.Continuity);
    }
}
