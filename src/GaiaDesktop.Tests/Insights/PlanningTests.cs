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
            var revision = ContinuityRevision + ContinuityWrites.Count;
            Assert.Equal(revision, data.GetProperty("revision").GetInt32());
            Assert.Equal("project", data.GetProperty("projectId").GetString());
            PlanningReads++;
            FocusGoalId = data.TryGetProperty("goalId", out var goal) ? goal.GetString() : null;
            DuringPlanning?.Invoke();
            if (Conflict)
                return new(HttpStatusCode.Conflict) { Content = JsonContent.Create(new { error = "conflict" }) };

            object value = path == "next"
                ? new InsightNextAction(revision, Clock.GetUtcNow(), 12, "no_fit", null, ["No uninterrupted window"])
                : new InsightComparison(revision, Clock.GetUtcNow(), "Postpone", null, null, [], ["Unknown calendar"]);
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
    public async Task RefreshKeepsTheRequestedStepUntilItIsClosedWithoutReplayingPlanning()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ReviewEnabled = true };
        var vm = api.ViewModel();
        var scope = new InsightScope("project");
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        var panel = vm.Continuity!;
        await vm.RecommendAsync(panel, 20, null, Fixture.GoalId, default);
        var original = panel.Planning!.Next!;

        for (var refresh = 0; refresh < 3; refresh++)
        {
            await vm.LoadAsync(InsightTab.Continuity, scope, default);
            Assert.NotSame(panel, vm.Continuity);
            panel = vm.Continuity!;
            var next = Assert.IsType<InsightNextCard>(panel.Planning!.Next);
            Assert.Equal(original.Summary, next.Summary);
            Assert.Equal(original.Focus, next.Focus);
            Assert.Equal(original.Limitations, next.Limitations);
        }

        panel.Planning!.Clear();
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        Assert.False(vm.Continuity!.Planning!.HasResult);
        Assert.Equal(1, api.PlanningReads);
        Assert.Empty(api.ContinuityWrites);
    }

    [Fact]
    public async Task RefreshRebindsAComparisonToTheCurrentGoalAndScopeChangesClearIt()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ReviewEnabled = true };
        var vm = api.ViewModel();
        var scope = new InsightScope("project");
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        var panel = vm.Continuity!;
        var goal = Assert.Single(panel.Goals);
        var change = new InsightScenario.Target(vm.Now.AddDays(1));
        await vm.CompareAsync(panel, goal, change, default);
        var original = panel.Planning!.Comparison!;

        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        var current = vm.Continuity!;
        var comparison = Assert.IsType<InsightComparisonCard>(current.Planning!.Comparison);
        Assert.Equal(original.AsOf, comparison.AsOf);
        Assert.Equal(original.Assumption, comparison.Assumption);
        Assert.Same(Assert.Single(current.Goals), comparison.Goal);
        Assert.NotSame(goal, comparison.Goal);
        await vm.CompareAsync(current, goal, change, default);
        Assert.Equal(1, api.PlanningReads);
        await vm.CompareAsync(current, comparison.Goal, change, default);
        Assert.Equal(2, api.PlanningReads);

        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        Assert.False(vm.Continuity!.Planning!.HasResult);
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        Assert.False(vm.Continuity!.Planning!.HasResult);
        Assert.Equal(2, api.PlanningReads);
        Assert.Empty(api.ContinuityWrites);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstRefreshKeepsOnlyThePreviewRequestedAfterConsecutiveGoalEdits(bool compare)
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ReviewEnabled = true, PreferencesRevision = 7 };
        var vm = api.ViewModel();
        var scope = new InsightScope("project");
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        await vm.RecommendAsync(vm.Continuity!, 20, null, null, default);

        api.DuringWrite = () => api.PreferencesRevision++;
        foreach (var title in new[] { "Review", "Publish" })
        {
            api.GoalTitle = title;
            await vm.SaveGoalAsync(vm.Continuity!, new(title, "active", [new("Write notes", false)], Fixture.GoalId), default);
            Assert.False(vm.Continuity!.Planning!.HasResult);
        }

        var saved = vm.Continuity!;
        Assert.Equal(9, saved.Revision);
        Assert.Equal(1, api.ContinuityReads);
        if (compare)
            await vm.CompareAsync(saved, Assert.Single(saved.Goals), new InsightScenario.Target(vm.Now.AddDays(1)), default);
        else
            await vm.RecommendAsync(saved, 20, null, Fixture.GoalId, default);

        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        var refreshed = vm.Continuity!;
        Assert.NotSame(saved, refreshed);
        if (compare)
            Assert.Same(Assert.Single(refreshed.Goals), refreshed.Planning!.Comparison?.Goal);
        else
            Assert.Equal("Publish", refreshed.Planning!.Next?.Focus);

        api.PreferencesRevision++;
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        Assert.False(vm.Continuity!.Planning!.HasResult);
        Assert.Equal(2, api.PlanningReads);
        Assert.Equal(2, api.ContinuityWrites.Count);
    }

    [Theory]
    [InlineData(7, 0, 8, true)]
    [InlineData(7, 0, 7, true)]
    [InlineData(6, 0, 8, false)]
    [InlineData(7, 1, 9, false)]
    [InlineData(7, 0, 9, false)]
    public async Task PostSavePreviewRequiresUnchangedPreferencesOrTheConfirmedWriteRevision(
        int initialPreferences, int additionalWrites, int refreshedPreferences, bool retained)
    {
        using var api = new Fixture
        {
            ContinuityEnabled = true, Planning = true, ReviewEnabled = true, PreferencesRevision = initialPreferences
        };
        var vm = api.ViewModel();
        var scope = new InsightScope("project");
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        api.DuringWrite = () =>
        {
            api.ContinuityRevision += additionalWrites;
            api.PreferencesRevision = refreshedPreferences;
        };

        await vm.CheckStepAsync(vm.Continuity!, Assert.Single(vm.Continuity!.Goals).Steps[0], default);
        Assert.Single(api.ContinuityWrites);
        await vm.RecommendAsync(vm.Continuity!, 20, null, null, default);
        Assert.True(vm.Continuity!.Planning!.HasNext);
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        Assert.Equal(retained, vm.Continuity!.Planning!.HasNext);
        Assert.Equal(1, api.PlanningReads);
    }

    [Fact]
    public async Task RefreshDiscardsThePreviewWhenPlanningInputsOrPermissionsChange()
    {
        var evidence = new InsightSituationLink("fc53daca-1920-4ed3-b838-2f39b3fcc506", "Review", "", "verified")
            { ItemRevision = 3 };
        var situation = new InsightSituation(Fixture.GoalId, "Ship", "", DateTimeOffset.UnixEpoch, [evidence], []);

        async Task VerifyAsync(Action<Fixture> change)
        {
            using var api = new Fixture
            {
                ContinuityEnabled = true,
                Planning = true,
                ReviewEnabled = true,
                WorkSchedule = [new(1, "09:00", "17:00")],
                Situations = [situation]
            };
            var vm = api.ViewModel();
            var scope = new InsightScope("project");
            await vm.LoadAsync(InsightTab.Continuity, scope, default);
            await vm.RecommendAsync(vm.Continuity!, 20, null, null, default);
            await vm.LoadAsync(InsightTab.Continuity, scope, default);
            Assert.True(vm.Continuity!.Planning!.HasNext);

            change(api);
            await vm.LoadAsync(InsightTab.Continuity, scope, default);
            Assert.False(vm.Continuity!.Planning?.HasResult ?? false);
            Assert.Equal(1, api.PlanningReads);
            Assert.Empty(api.ContinuityWrites);
        }

        await VerifyAsync(api => api.ContinuityRevision++);
        await VerifyAsync(api => api.PreferencesRevision++);
        await VerifyAsync(api => api.GoalTitle = "Renamed");
        await VerifyAsync(api => api.ContinuityZone = "America/New_York");
        await VerifyAsync(api => api.WorkSchedule = [new(1, "09:00", "12:00")]);
        await VerifyAsync(api => api.Situations = [situation with { Links = [evidence with { ItemRevision = 4 }] }]);
        await VerifyAsync(api => api.Situations = [situation with { Links = [evidence with { Title = "Updated" }] }]);
        await VerifyAsync(api => api.Situations = []);
        await VerifyAsync(api => api.Planning = false);
    }

    [Fact]
    public async Task AWithdrawalClearsAnOpenPreviewEvenWhenTheSameSnapshotReturns()
    {
        using var api = new Fixture { ContinuityEnabled = true, Planning = true, ReviewEnabled = true };
        var vm = api.ViewModel();
        var scope = new InsightScope("project");
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        var panel = vm.Continuity!;
        await vm.RecommendAsync(panel, 20, null, Fixture.GoalId, default);
        Assert.True(panel.Planning!.HasResult);

        vm.ClearPrivateContent();
        Assert.Null(vm.Continuity);
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        Assert.Equal(panel.Revision, vm.Continuity!.Revision);
        Assert.False(vm.Continuity.Planning!.HasResult);
        Assert.Equal(1, api.PlanningReads);
        Assert.Empty(api.ContinuityWrites);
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
        Assert.Null(budget.Minutes);
        Assert.Equal(now.AddDays(1), budget.Until);
        budget.StartTime += TimeSpan.FromMinutes(1);
        Assert.Contains("24 hours", budget.Validate("until", 0, null, null, now));
        Assert.Null(budget.Until);

        budget.StartTime -= TimeSpan.FromMinutes(1);
        Assert.Empty(budget.Validate("until", 0, null, null, now));
        Assert.Equal(now.AddDays(1), budget.Until);
        Assert.Empty(budget.Validate("schedule", 0, null, null, now));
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
        Assert.Null(editor.Scenario);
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
