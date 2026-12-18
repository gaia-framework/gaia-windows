using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    private sealed partial class Fixture
    {
        public int PlanningReads { get; private set; }

        public string? FocusGoalId { get; private set; }

        public Action? DuringPlanning { get; set; }

        private async Task<HttpResponseMessage> PlanAsync(string path, HttpRequestMessage request, CancellationToken token)
        {
            var data = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Assert.Equal(7, data.GetProperty("revision").GetInt32());
            Assert.Equal("project", data.GetProperty("projectId").GetString());
            PlanningReads++;
            FocusGoalId = data.TryGetProperty("goalId", out var goal) ? goal.GetString() : null;
            DuringPlanning?.Invoke();
            if (Conflict)
                return new(HttpStatusCode.Conflict) { Content = JsonContent.Create(new { error = "conflict" }) };

            object value = path == "next"
                ? new InsightNextAction(7, Clock.GetUtcNow(), 12, "no_fit", null, ["No uninterrupted window"])
                : new InsightComparison(7, Clock.GetUtcNow(), "Postpone", null, null, [], ["Unknown calendar"]);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
        }
    }

    [Fact]
    public async Task ARecommendationCanFocusOnlyOnAnActiveGoalFromTheDisplayedDestination()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new("project"), default);
        var panel = vm.Continuity!;
        var editor = new InsightPlanningEditor(panel, null, vm.Now);
        Assert.Equal(["", Fixture.GoalId], editor.FocusOptions.Select(item => item.Value));
        await vm.RecommendAsync(panel, 20, null, "unrelated", default);
        Assert.Equal(0, api.PlanningReads);
        await vm.RecommendAsync(panel, 20, null, Fixture.GoalId, default);
        Assert.Equal(Fixture.GoalId, api.FocusGoalId);
        var result = panel.Planning!.Next!;
        Assert.Equal(Assert.Single(panel.Goals).Title, result.Focus);
        Assert.Contains((panel.PlanningZone ?? TimeZoneInfo.Utc).Id, result.Summary);
        var oneMinute = new InsightNextCard(new(7, vm.Now, 1, "recommended",
            new("Open notes", 1, "default", "Prepare for review"), []), panel);
        Assert.StartsWith("1 minute available", oneMinute.Summary);
        Assert.Equal("About 1 minute · Default estimate", oneMinute.Estimate);
        Assert.Equal(1, api.PlanningReads);
    }

    [Fact]
    public async Task RecommendationsHighlightTheStepAndExpireWhenMilestonesChangeAtTheSameRevision()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new("project"), default);
        var panel = vm.Continuity!;
        var goal = Assert.Single(panel.Goals);
        var recommended = new InsightNextAction(panel.Revision, vm.Now, 20, "recommended",
            new(goal.Title, 12, "owner", "Keep the release on time.", goal.Data.Id, Step: "Write notes"), []);
        foreach (var focus in new[] { null, goal.Data.Id })
        {
            var card = new InsightNextCard(recommended, panel, focus);
            Assert.Equal(goal.Title, card.Focus);
            Assert.Equal("Write notes", card.Title);
        }

        await vm.RecommendAsync(panel, 20, null, goal.Data.Id, default);
        Assert.True(panel.Planning!.HasResult);
        api.AllStepsDone = true;
        await vm.LoadAsync(InsightTab.Continuity, new("project"), default);
        Assert.Equal(panel.Revision, vm.Continuity!.Revision);
        Assert.False(vm.Continuity.Planning!.HasResult);
        await vm.RecommendAsync(panel, 20, null, goal.Data.Id, default);
        await vm.CompareAsync(panel, goal, new InsightScenario.Effort(1, 30), default);
        Assert.Equal(1, api.PlanningReads);
        Assert.False(vm.Continuity.Planning.HasResult);
    }

    [Fact]
    public async Task FullyCheckedGoalsAreExcludedButOtherWorkCanStillBeRequested()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, AllStepsDone = true, ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new("project"), default);
        var panel = vm.Continuity!;
        var editor = new InsightPlanningEditor(panel, null, vm.Now);
        Assert.Empty(Assert.Single(editor.FocusOptions).Value);
        var goal = Assert.Single(panel.Goals);
        Assert.False(goal.CanCompare);
        await vm.RecommendAsync(panel, 20, null, goal.Data.Id, default);
        await vm.CompareAsync(panel, goal, new InsightScenario.Target(vm.Now.AddDays(1)), default);
        Assert.Equal(0, api.PlanningReads);
        await vm.RecommendAsync(panel, 20, null, null, default);
        Assert.Equal(1, api.PlanningReads);
        Assert.Null(api.FocusGoalId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task InteractivePlanningNeedsExplicitSupportAndARequest(bool? capability)
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = capability, ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new("project"), default);
        var panel = vm.Continuity!;
        Assert.Equal(0, api.PlanningReads);
        await vm.RecommendAsync(panel, 20, null, null, default);
        Assert.Equal(capability == true ? 1 : 0, api.PlanningReads);
        if (capability == true)
        {
            Assert.Contains("No outstanding", panel.Planning!.Next!.Title);
            var goal = Assert.Single(panel.Goals);
            await vm.CompareAsync(panel, goal, new InsightScenario.Target(vm.Now.AddDays(1)), default);
            Assert.Null(panel.Planning.Next);
            Assert.Contains("Unknown calendar", panel.Planning.Comparison!.Limitations);
            Assert.Null(goal.Data.TargetAt);
            await vm.LoadAsync(InsightTab.Continuity, new(), default);
            await vm.RecommendAsync(panel, 15, null, null, default);
            Assert.Equal(2, api.PlanningReads);
            Assert.False(vm.Continuity!.Planning!.HasResult);
        }

        Assert.Empty(api.ContinuityWrites);
    }

    [Fact]
    public async Task AConflictOrOwnerSwitchClearsResultsWithoutReplayingTheRequest()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ReviewEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new("project"), default);
        var panel = vm.Continuity!;
        await vm.RecommendAsync(panel, 15, null, null, default);
        api.Conflict = true;
        await vm.RecommendAsync(panel, 20, null, null, default);
        Assert.NotSame(panel, vm.Continuity);
        Assert.False(vm.Continuity!.Planning!.HasResult);
        Assert.Contains("another device", vm.Message);
        api.Conflict = false;
        api.DuringPlanning = api.SignOut;
        await vm.RecommendAsync(vm.Continuity, 20, null, null, default);
        Assert.Null(vm.Continuity);
        Assert.Empty(api.ContinuityWrites);
        Assert.Equal(3, api.PlanningReads);
    }

    [Fact]
    public async Task BudgetCountsElapsedHoursAcrossClockChangesAndForecastsEndAtSixWeeks()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ContinuityZone = "America/New_York" };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        var panel = vm.Continuity!;
        var now = new DateTimeOffset(2027, 3, 13, 17, 0, 0, TimeSpan.Zero);
        var budget = new InsightPlanningEditor(panel, null, now)
        {
            StartDate = now.AddDays(1),
            StartTime = TimeSpan.FromHours(13)
        };
        Assert.NotEmpty(budget.Validate("minutes", double.NaN, null, null, now));
        Assert.NotEmpty(budget.Validate("minutes", Math.BitIncrement(1), null, null, now));
        Assert.Empty(budget.Validate("minutes", 1440, null, null, now));
        Assert.Equal(1440, budget.Minutes);
        Assert.Empty(budget.Validate("until", 0, null, null, now));
        Assert.Equal(now.AddDays(1), budget.Until);
        budget.StartTime += TimeSpan.FromMinutes(1);
        Assert.Contains("24 hours", budget.Validate("until", 0, null, null, now));
        Assert.Null(budget.Until);

        var editor = new InsightPlanningEditor(panel, Assert.Single(panel.Goals), now)
        {
            StartDate = now.AddDays(42),
            StartTime = TimeSpan.FromHours(13),
            EndDate = now.AddDays(43),
            EndTime = TimeSpan.FromHours(13)
        };
        Assert.Empty(editor.Validate("target", 0, null, null, now));
        Assert.Contains("six weeks", editor.Validate("busy", 0, null, null, now));
        editor.StartDate = now.AddDays(43);
        Assert.Contains("six weeks", editor.Validate("target", 0, null, null, now));
        Assert.Null(editor.Scenario);
    }

    [Fact]
    public async Task InvalidLocalTimesAndCompletedMilestonesCannotBeSubmitted()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ContinuityZone = "America/New_York" };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        var panel = vm.Continuity!;
        var now = new DateTimeOffset(2027, 3, 14, 1, 0, 0, TimeSpan.Zero);
        var goal = Assert.Single(panel.Goals);
        var editor = new InsightPlanningEditor(panel, goal, now)
        {
            StartDate = new DateTimeOffset(2027, 3, 14, 0, 0, 0, TimeSpan.Zero),
            StartTime = TimeSpan.FromHours(2.5)
        };
        Assert.DoesNotContain(editor.Options, option => option.Value == "dependency");
        Assert.NotEmpty(editor.Validate("target", 20, null, null, now));
        Assert.Null(editor.Scenario);
        Assert.NotEmpty(editor.Validate("effort", 10, goal.Steps[1], null, now));
        Assert.Empty(editor.Validate("effort", 10, goal.Steps[0], null, now));
        Assert.Equal(new InsightScenario.Effort(1, 10), editor.Scenario);
        Assert.NotEmpty(editor.Validate("effort", 10.5, goal.Steps[0], null, now));
        Assert.Null(editor.Scenario);
        Assert.Equal(0, api.PlanningReads);
    }
}
