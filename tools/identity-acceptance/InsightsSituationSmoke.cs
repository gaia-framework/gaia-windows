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
    private static async Task VerifySituationsAsync(Window window, Frame frame, InsightsPage page,
        InsightsViewModel vm, InsightsClient client)
    {
        var surface = (Grid)window.Content;
        var pane = await OpenContinuityAsync(page, vm);
        var current = Required(vm.Continuity);
        var initial = current.Situations.SelectMany(card => card.Evidence.Concat(card.Options))
            .FirstOrDefault(link => link.CanConfirm);
        Require(initial != null && current.HasBudget, "Expected a suggested or available insight and an investigation budget.");
        var goal = initial.Situation.Id;
        var item = initial.Data.ItemId;
        var scroll = (ScrollViewer)pane.FindName("Scroll");
        await Shot(surface, "situations.png");

        await OpenSituationLinksAsync(pane, goal, item, initial.Data.Relationship == "available");
        await Shot(surface, "review-links.png");
        var open = Desc<HyperlinkButton>(pane).First(b => b.DataContext is InsightRelatedItem link && link.Id == item &&
            link.Label == "Open insight");
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(open).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => vm.Selected?.Data.Id == item && !vm.Busy);
        await Shot(surface, "situation-insight.png");
        Invoke((Button)page.FindName("CloseItem"));
        await Until(() => vm.Selected == null && !vm.Busy);
        Trace("Opened the linked insight within the original scope.");

        await DecideLinkAsync(frame, pane, vm, client, initial, "confirm", "confirmed");
        var history = Desc<Expander>(pane).First(e => e.DataContext is InsightSituationCard card &&
            card.Data.Id == goal && e.Header is string header && header.StartsWith("History", StringComparison.Ordinal));
        history.IsExpanded = true;
        history.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.25 });
        await Until(() => Desc<TextBlock>(history).Any(text => text.DataContext is InsightHistoryRow entry &&
            entry.Data.Detail.Contains("Linked", StringComparison.OrdinalIgnoreCase)));
        await Shot(surface, "situation-history.png");
        history.IsExpanded = false;
        window.AppWindow.Resize(new(478, 900));
        surface.RequestedTheme = ElementTheme.Light;
        await OpenSituationLinksAsync(pane, goal, item, false);
        await Shot(surface, "linked-compact.png");
        await DecideLinkAsync(frame, pane, vm, client, initial, "exclude", "excluded");
        await OpenSituationLinksAsync(pane, goal, item, true);
        await Shot(surface, "excluded-compact.png");
        await DecideLinkAsync(frame, pane, vm, client, initial, "restore", null);

        async Task SetLimitAsync(int limit)
        {
            var before = vm.Continuity;
            var box = (NumberBox)pane.FindName("InvestigationLimit");
            var save = (Button)pane.FindName("SaveBudget");
            box.Value = limit;
            await Until(() => save.IsEnabled);
            Invoke(save);
            await Until(() => !vm.Busy && vm.Continuity != before);
            Require((await client.GetContinuityAsync()).InvestigationLimit == limit, "Daily investigation limit was not saved.");
        }

        var original = current.Budget?.Limit ?? throw new InvalidOperationException("Investigation budget is missing.");
        await SetLimitAsync(original == 0 ? 1 : 0);
        await SetLimitAsync((int)original);
        scroll.ChangeView(null, 0, null, true);
        await Shot(surface, "situations-compact.png");
        Trace("The account investigation limit was updated and restored.");
        var learning = Desc<HyperlinkButton>(pane).First(b => b.Content as string == "Learning settings");
        ((IInvokeProvider)new HyperlinkButtonAutomationPeer(learning).GetPattern(PatternInterface.Invoke)).Invoke();
        await Until(() => !vm.Busy && vm.Settings != null &&
            ((ComboBox)page.FindName("CompactSettings")).SelectedItem as string == "Learning and reflections");
        await Shot(surface, "learning-settings.png");
        Invoke(Desc<Button>(page).First(b => b.Content as string == "Cancel"));
        await Until(() => !vm.Busy && vm.Continuity != null);
        Trace("Learning shortcut opened the correct section and returned to the goal.");
    }

    private static async Task OpenSituationLinksAsync(InsightContinuityView pane, string goal, string item, bool options)
    {
        var target = options ? "Manage links" : "Evidence and suggestions";
        pane.UpdateLayout();
        var block = Desc<Expander>(pane).First(e => e.DataContext is InsightSituationCard card &&
            card.Data.Id == goal && e.Header is string header && header.StartsWith(target, StringComparison.Ordinal));
        block.IsExpanded = true;
        block.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.36 });
        await Until(() => Desc<Button>(block).Any(b => b.DataContext is InsightSituationConnection link &&
            link.Data.ItemId == item));
    }

    private static async Task DecideLinkAsync(Frame frame, InsightContinuityView pane, InsightsViewModel vm,
        InsightsClient client, InsightSituationConnection initial, string decision, string? expected)
    {
        var surface = (Grid)frame.Parent;
        var goal = initial.Situation.Id;
        var item = initial.Data.ItemId;
        var before = vm.Continuity;
        var button = Desc<Button>(pane).First(b => b.DataContext is InsightSituationConnection row &&
            row.Data.ItemId == item && row.Situation.Id == goal && b.Tag as string == decision &&
            b.Visibility == Visibility.Visible);
        var versioned = decision == "confirm" && button.DataContext is InsightSituationConnection { CanChoose: true };
        if (versioned)
        {
            var picker = Desc<ComboBox>(pane).First(box => ReferenceEquals(box.DataContext, button.DataContext));
            picker.SelectedItem = ((InsightSituationConnection)button.DataContext).Relations.Single(choice => choice.Value == "blocks");
            await Shot(surface, "situation-relationship.png");
        }

        Invoke(button);
        if (decision == "exclude")
        {
            await Until(() => OpenDialog(frame)?.PrimaryButtonText == "Exclude");
            await Shot(OpenDialog(frame)!, "exclude.png");
            Invoke(Desc<Button>(OpenDialog(frame)).First(b => b.Content as string == "Exclude"));
        }

        await Until(() => !vm.Busy && vm.Continuity != before && OpenDialog(frame) == null);
        var updated = await client.GetContinuityAsync();
        var row = Required(updated.Situations).Single(s => s.Id == goal).Links.Single(link => link.ItemId == item);
        Require(expected == null ? row.Relationship is "available" or "suggested" : row.Relationship == expected,
            "Unexpected link state after " + decision);
        if (versioned)
            Require(row.Relation == "blocks", "The reviewed relationship was not retained.");

        Trace($"Verified {decision} via Windows and a second SDK read at revision {updated.Revision}.");
    }

    private static async Task VerifyClarificationAsync(Window window, InsightsPage page, InsightsViewModel vm,
        InsightsClient client)
    {
        var saved = await client.GetPreferencesAsync();
        Require(!saved.Personalize && !(saved.Reliability?.LearnOutcomes ?? true) &&
            !saved.Push && !saved.Toast && !saved.Voice && !(vm.Continuity?.HasSignals ?? true),
            "Use a disposable owner with feedback learning and delivery off.");
        var rows = (await client.ListAsync()).Items.Where(item => item.Kind == "commitment" && item.State == "active"
            && item.Evidence is [{ Source: "memory" }, ..]).Take(4).ToList();
        Require(rows.Count == 4, "Four active commitments are needed to compare conflicting answers.");
        var enabled = await client.SavePreferencesAsync(saved with
        {
            Personalize = true,
            Reliability = saved.Reliability with { LearnOutcomes = true }
        });
        try
        {
            for (var index = 0; index < rows.Count; index++)
            {
                var current = await client.GetAsync(rows[index].Id);
                await client.RespondAsync(current.Id, current.Revision, index % 2 == 0 ? "useful" : "incorrect");
            }

            window.AppWindow.Resize(new(1300, 860));
            var prior = vm.Continuity;
            Invoke((Button)page.FindName("ReloadButton"));
            await Until(() => !vm.Busy && vm.Continuity != prior);
            var pane = (InsightContinuityView)page.FindName("ContinuityPane");
            var question = vm.Continuity?.Suggestions.FirstOrDefault(row => row.Data.Question);
            Require(!string.IsNullOrWhiteSpace(question?.Data.Evidence), "Expected a question supported by mixed outcomes.");
            foreach (var label in new[] { "Yes, apply", "Restore ranking", "No thanks" })
            {
                var button = await AdviceButtonAsync(pane, label);
                if (label == "Yes, apply")
                {
                    button.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.6 });
                    await Shot(window.Content, "clarification.png");
                }

                var revision = Required(vm.Continuity).Revision;
                Invoke(button);
                await Until(() => !vm.Busy && vm.Continuity?.Revision == revision + 1);
            }

            Require((await client.GetContinuityAsync()).Suggestions.All(row => row.Id != question.Data.Id),
                "Dismissed question was offered again.");
            var after = await client.GetPreferencesAsync();
            Require(!after.Push && !after.Toast && !after.Voice && saved.Sources.ToHashSet().SetEquals(after.Sources),
                "Clarification changed permissions.");
            Trace("Mixed ratings prompted an evidence-backed question. Applied, restored and dismissed it without enabling delivery.");
        }
        finally
        {
            var latest = await client.GetPreferencesAsync();
            if (latest.Revision >= enabled.Revision && latest.Revision <= enabled.Revision + 3)
                await client.SavePreferencesAsync(saved with { Revision = latest.Revision });
        }
    }
}
