using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    private sealed partial class Fixture
    {
        public string SituationItemState { get; init; } = "active";
    }

    private static InsightSituation Situation(params string[] relationships)
    {
        var links = relationships.Select(name =>
            new InsightSituationLink(Guid.NewGuid().ToString(), "Build on Windows", "Evidence", name)).ToList();
        var now = DateTimeOffset.UtcNow;
        return new(Guid.NewGuid().ToString(), "Release", "Waiting for checks", now, links,
            [new(now.AddHours(-1), "Older"), new(now, "Latest")]);
    }

    [Fact]
    public void ChangedEvidenceNeedsReviewAndOnlyVersionedItemsOfferRelationshipChoices()
    {
        var situation = Situation("confirmed", "verified", "excluded");
        var legacy = new InsightSituationConnection(situation, situation.Links[0]);
        Assert.False(legacy.CanChoose || legacy.CanConfirm);

        var link = new InsightSituationConnection(situation, situation.Links[1] with
        {
            Relation = "blocks", NeedsReview = true, ItemRevision = 2
        });
        Assert.Equal("blocks", link.Selection.Value);
        Assert.Equal(7, link.Relations.Count);
        Assert.True(link.CanChoose && link.CanConfirm);
        Assert.NotEmpty(link.ReviewNotice);
        Assert.False(new InsightSituationConnection(situation, situation.Links[2] with { ItemRevision = 1 }).CanChoose);
    }

    [Fact]
    public void EstablishedLinksComeFirstAndChangedSuggestionsRequireCurrentEvidence()
    {
        var data = Situation("suggested", "verified");
        var card = new InsightSituationCard(data with
        {
            Links = [data.Links[0] with { NeedsReview = true }, data.Links[1] with { ItemRevision = 1 }]
        });
        Assert.Equal("verified", card.Evidence[0].Data.Relationship);
        Assert.True(card.Evidence[0].CanConfirm);
        Assert.False(card.Evidence[1].CanConfirm);
    }

    [Fact]
    public void SituationSeparatesPossibleConnectionsAndRejectsUnknownStates()
    {
        var data = Situation("verified", "confirmed", "suggested", "available", "excluded", "future");
        var card = new InsightSituationCard(data);
        Assert.Equal("Latest", card.History[0].Data.Detail);
        Assert.Equal(3, card.Evidence.Count);
        Assert.Equal(2, card.Options.Count);
        Assert.All(card.Evidence, row => Assert.True(row.CanExclude));
        Assert.All(card.Options, row => Assert.False(row.CanExclude));
        Assert.Equal("suggested", Assert.Single(card.Evidence, row => row.CanConfirm).Data.Relationship);
        Assert.Equal("available", Assert.Single(card.Options, row => row.CanConfirm).Data.Relationship);
        Assert.Equal("excluded", Assert.Single(card.Options, row => row.CanRestore).Data.Relationship);
        Assert.False(card.Contains(data.Links[^1].ItemId));
        Assert.False(card.Options[0].Allows("unknown"));
    }

    [Fact]
    public void SituationAndMilestonesShareACardWithOneExplicitLinkPerSource()
    {
        var situation = Situation("suggested", "confirmed");
        var source = situation.Links[0].ItemId;
        var goal = new InsightGoal(situation.Id, situation.Title, "active", [new("Check progress", false, "")], [source, "goal-update"]);
        var response = new InsightContinuity(1, false, false, false, false, [goal], [], [], []) { Situations = [situation] };
        var panel = new InsightContinuityPanel(response, new(), "Personal");
        var card = Assert.Single(panel.Goals);
        Assert.Equal("goal-update", Assert.Single(card.Links).Id);
        Assert.Equal("Check progress", Assert.Single(card.Steps).Step.Label);
        Assert.Same(Assert.Single(panel.Situations), card.Situation);
        Assert.True(panel.Contains(source));
        Assert.False(panel.ShowGroups);
    }

    [Fact]
    public async Task SituationRequiresTheCurrentViewAndRejectsStaleAndInvalidDecisions()
    {
        using var api = new Fixture { ContinuityEnabled = true, ReviewEnabled = true, Situations = [Situation("suggested")] };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new("project", "who"), default);
        var panel = Assert.IsType<InsightContinuityPanel>(vm.Continuity);
        var link = Assert.Single(Assert.Single(panel.Situations).Evidence);
        Assert.True(panel.Contains(link.Link.Id));
        await vm.ReviewSituationLinkAsync(panel, link, "restore", default);
        await vm.ReviewSituationLinkAsync(panel, link with { }, "confirm", default);
        Assert.Empty(api.ContinuityWrites);
        await vm.ReviewSituationLinkAsync(panel, link, "confirm", default);
        var change = Assert.Single(api.ContinuityWrites);
        Assert.Equal("project", change.GetProperty("projectId").GetString());
        Assert.Equal("who", change.GetProperty("assistantId").GetString());
        Assert.Equal("confirm", change.GetProperty("decision").GetString());
        Assert.Equal(link.Data.ItemId, change.GetProperty("itemId").GetString());
        await vm.ReviewSituationLinkAsync(panel, link, "exclude", default);
        Assert.Single(api.ContinuityWrites);
        var current = Assert.IsType<InsightContinuityPanel>(vm.Continuity);
        api.Conflict = true;
        await vm.ReviewSituationLinkAsync(current, current.Situations[0].Evidence[0], "exclude", default);
        Assert.Contains("another device", vm.Message);
        Assert.NotSame(current, vm.Continuity);
        vm.Invalidate();
        Assert.Null(vm.Continuity);
    }

    [Theory]
    [InlineData("resolved", true)]
    [InlineData("dismissed", true)]
    [InlineData("snoozed", true)]
    [InlineData("withdrawn", false)]
    [InlineData("expired", false)]
    [InlineData("unknown", false)]
    public async Task SituationOpensAuthorizedHistoryWithoutActiveActions(string state, bool visible)
    {
        var situation = Situation("confirmed");
        using var api = new Fixture { ContinuityEnabled = true, Situations = [situation], SituationItemState = state };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        await vm.SelectAsync(situation.Links[0].ItemId, default);
        Assert.Equal(visible, vm.Selected != null);
        Assert.False(vm.ShowActions);
        api.ItemScope = new("project");
        await vm.SelectAsync(situation.Links[0].ItemId, default);
        Assert.Null(vm.Selected);
    }

    [Fact]
    public async Task InvestigationLimitAllowsZeroNeverGrantsAccessAndIgnoresInvalidOrOutdatedChanges()
    {
        using var api = new Fixture { ContinuityEnabled = true, InvestigationLimit = 3 };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        var panel = Assert.IsType<InsightContinuityPanel>(vm.Continuity);
        var editor = Assert.IsType<InsightInvestigationBudget>(panel.Budget);
        foreach (var limit in new[] { 3, double.NaN, double.PositiveInfinity, -1, 1.5, 13 })
        {
            editor.Limit = limit;
            await vm.SaveInvestigationBudgetAsync(panel, default);
        }

        Assert.Empty(api.ContinuityWrites);
        editor.Limit = 0;
        await vm.SaveInvestigationBudgetAsync(panel, default);
        editor.Limit = 12;
        await vm.SaveInvestigationBudgetAsync(panel, default);
        var change = Assert.Single(api.ContinuityWrites);
        Assert.Equal(3, change.EnumerateObject().Count());
        Assert.Equal(0, change.GetProperty("investigationLimit").GetInt32());
    }

    [Fact]
    public void OlderServersHideUnsupportedOptionsAndQuestionsRemainExplicit()
    {
        var response = new InsightContinuity(1, false, false, false, false, [], [], [], []);
        var panel = new InsightContinuityPanel(response, new(), "Personal");
        Assert.False(panel.HasBudget);
        Assert.False(panel.HasSituations);
        var card = new InsightSuggestionCard(new("id", "Wait for the briefing?") { Question = true, Effect = "briefing" });
        Assert.Equal("Yes, apply", card.Label);
        Assert.Equal("No thanks", card.DismissLabel);
        Assert.True(card.CanApply);
    }
}
