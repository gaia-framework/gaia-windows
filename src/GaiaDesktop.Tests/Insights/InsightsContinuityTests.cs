using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Tests.Insights;

public sealed partial class InsightsTests
{
    [Theory]
    [InlineData(false, false, "")]
    [InlineData(false, true, "channels,briefing")]
    [InlineData(true, false, "ranking,channels,briefing")]
    [InlineData(true, true, "ranking,channels,briefing")]
    public void SuggestionsRespectTheSavedLearningGrants(bool outcomes, bool behavior, string expected)
    {
        var data = new InsightContinuity(1, false, true, false, false, [], [], [], [])
        {
            Suggestions =
            [
                new("ranking", "Rank"),
                new("channels", "Deliver") { Effect = "channels" },
                new("unknown", "Unsupported") { Effect = "unknown" },
                new("briefing", "Hold") { Effect = "briefing" }
            ]
        };
        var saved = new InsightPreferences { Reliability = new() { LearnOutcomes = outcomes, LearnBehavior = behavior } };
        var panel = new InsightContinuityPanel(data, saved, "Personal");
        Assert.Equal(expected, string.Join(",", panel.Suggestions.Select(card => card.Data.Id)));
        Assert.Equal("No related updates to group right now.", panel.CatchUpNote);
        Assert.Empty(new InsightContinuityPanel(data, new(), "Personal").Suggestions);
    }

    private sealed partial class Fixture
    {
        public bool? ContinuityEnabled { get; init; }

        public bool? Planning { get; set; }

        public int ContinuityRevision { get; set; } = 7;

        public string GoalTitle { get; set; } = "Ship";

        public bool AllStepsDone { get; set; }

        public const string GoalId = "d278104a-5265-4132-bf2c-7ffbee745356";

        public int ContinuityReads { get; private set; }

        public bool Conflict { get; set; }

        public Action? DuringWrite { get; set; }

        public List<JsonElement> ContinuityWrites { get; } = [];

        public InsightSuggestion[] Suggestions { get; init; } = [new("suggestion", "Group meetings")];

        public InsightSituation[]? Situations { get; set; }

        public int? InvestigationLimit { get; init; }

        public bool? SpokenBriefings { get; set; }

        public InsightWorkday[]? WorkSchedule { get; set; }

        public string? ContinuityZone { get; set; }

        private async Task<HttpResponseMessage> ContinuityAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Post)
            {
                ContinuityWrites.Add(await request.Content!.ReadFromJsonAsync<JsonElement>(token));
                DuringWrite?.Invoke();
                if (Conflict)
                    return new(HttpStatusCode.Conflict) { Content = JsonContent.Create(new { error = "conflict" }) };
            }
            else
                ContinuityReads++;

            var view = new InsightContinuity(ContinuityRevision + ContinuityWrites.Count, false, true, false, false,
                [new(Planning == true ? GoalId : "goal", Conflict ? "Other device" : GoalTitle, "active",
                    [new("Write notes", AllStepsDone, ""), new("pr owner/repo#23", true, "Merged")], ["item"])],
                [new("signal", "meeting", "Less often", Clock.GetUtcNow().AddDays(1))],
                [new("Upcoming", "Tomorrow", ["item"], false), new("Urgent", "Today", ["urgent"], true)],
                ["Review meetings"])
            {
                ContextualPlanning = Planning,
                Suggestions = Suggestions,
                Situations = Situations,
                InvestigationLimit = InvestigationLimit,
                SpokenBriefings = SpokenBriefings,
                WorkSchedule = WorkSchedule,
                TimeZone = ContinuityZone
            };
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(view) };
        }
    }

    [Theory]
    [InlineData(null, true, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, false)]
    public async Task ContinuityRequiresAnActiveAccountAndServerSupport(bool? supported, bool enabled, bool paused, bool shadow)
    {
        using var api = new Fixture { ContinuityEnabled = supported, Enabled = enabled, Paused = paused, Shadow = shadow };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        Assert.False(vm.CanUseContinuity);
        Assert.Null(vm.Continuity);
        Assert.Equal(0, api.ContinuityReads);
        Assert.Equal(InsightTab.Inbox, vm.Tab);
    }

    [Fact]
    public async Task GoalsAndRelatedDetailsStayInTheOriginalDestinationAndUseReturnedRevisions()
    {
        var scope = new InsightScope("project", "who");
        using var api = new Fixture { ContinuityEnabled = true, ReviewEnabled = true, ItemScope = scope };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, scope, default);
        var panel = Assert.IsType<InsightContinuityPanel>(vm.Continuity);
        Assert.Equal("Project · Assistant", panel.Destination);
        Assert.Equal("Urgent · Urgent", panel.Groups[0].Heading);
        Assert.Equal("Review meetings", Assert.Single(panel.Reflections));
        Assert.Equal("Less often", Assert.Single(panel.Signals).Data.Reason);
        var goal = Assert.Single(panel.Goals);
        Assert.Contains("Dependencies", goal.TrackingNote);
        Assert.Equal("Manual steps · 0 of 1 complete", goal.Progress);
        Assert.False(goal.Steps[1].CanCheck);
        await vm.CheckStepAsync(panel, goal.Steps[1], default);
        Assert.Empty(api.ContinuityWrites);
        await vm.CheckStepAsync(panel, goal.Steps[0], default);
        var write = Assert.Single(api.ContinuityWrites);
        Assert.Equal("project", write.GetProperty("projectId").GetString());
        Assert.Equal("who", write.GetProperty("assistantId").GetString());
        Assert.Equal(7, write.GetProperty("revision").GetInt32());
        Assert.True(write.GetProperty("steps")[0].GetProperty("done").GetBoolean());
        Assert.False(write.GetProperty("steps")[1].GetProperty("done").GetBoolean());
        Assert.Equal(8, vm.Continuity!.Revision);
        await vm.DeleteGoalAsync(panel, goal, default);
        Assert.Single(api.ContinuityWrites);
        await vm.ForgetSignalsAsync(vm.Continuity, vm.Continuity.Signals[0], default);
        Assert.Equal(8, api.ContinuityWrites[^1].GetProperty("revision").GetInt32());
        await vm.SelectAsync("item", default);
        Assert.Equal("Related evidence", vm.Selected?.Investigation);
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        Assert.Null(vm.Selected);
        await vm.SelectAsync("item", default);
        Assert.Null(vm.Selected);
        await vm.ForgetSignalsAsync(panel, null, default);
        Assert.Equal(2, api.ContinuityWrites.Count);
    }

    [Fact]
    public async Task ContinuityRejectsStaleActionsAndClearsPrivateDataOnAccountChange()
    {
        using var api = new Fixture { ContinuityEnabled = true };
        var vm = api.ViewModel();
        await vm.LoadAsync(InsightTab.Continuity, new(), default);
        var panel = Assert.IsType<InsightContinuityPanel>(vm.Continuity);
        var available = Assert.Single(panel.Choices, c => c.CanChange);
        Assert.False(available.Change.SmartCatchUp);
        await vm.ChangeLearningAsync(panel, panel.Choices[2], default);
        Assert.Empty(api.ContinuityWrites);
        api.Conflict = true;
        await vm.ChangeLearningAsync(panel, available, default);
        Assert.Equal(2, api.ContinuityReads);
        Assert.Equal("Other device", vm.Continuity!.Goals[0].Data.Title);
        Assert.Contains("another device", vm.Message);
        api.Conflict = false;
        api.DuringWrite = api.SignOut;
        await vm.ForgetSignalsAsync(vm.Continuity, null, default);
        Assert.Null(vm.Continuity);
        Assert.False(vm.CanInteract);
    }

    [Theory]
    [InlineData("pr owner/repo#123", true)]
    [InlineData("release owner/repo v1.2.3", true)]
    [InlineData("npm @scope/pkg@1.2.3", true)]
    [InlineData("npm pkg@1.2.3-rc.4", true)]
    [InlineData("consumer owner/app @scope/pkg@1.2.3", true)]
    [InlineData("npm @scope/pkg", false)]
    [InlineData("pr owner/repo", false)]
    [InlineData("consumer owner/app anything", false)]
    [InlineData("release malformed tag", false)]
    public void TrackerStepsAreReadOnlyAndMustMatchTheReservedSyntax(string label, bool valid)
    {
        var editor = new InsightGoalEditor(new("goal", "Ship", "paused", [new(label, true, "Verified")], []));
        Assert.True(InsightGoalEditor.IsTracker(label));
        var payload = editor.Build();
        Assert.Equal(valid, payload != null);
        if (payload != null)
        {
            Assert.Equal("paused", payload.State);
            Assert.False(payload.Steps[0].Done);
        }
    }

    [Fact]
    public void AutomaticProgressRequiresAnActiveGoalAndAllReleasePermissions()
    {
        InsightContinuityPanel Panel(string state, bool category = true, bool investigate = true, bool background = true)
        {
            var goal = new InsightGoal("goal", "Publish", state, [new("npm pkg@1.2.3", false, "Not published")], []);
            var data = new InsightContinuity(1, false, false, background, false, [goal], [], [], []);
            return new(data, new InsightPreferences
            {
                Investigate = investigate,
                Categories = category ? ["dependency"] : []
            }, "Personal");
        }

        var active = Panel("active").Goals[0];
        Assert.Equal("0 of 1 complete", active.Progress);
        Assert.True(active.Steps[0].ShowCheck);
        Assert.False(active.Steps[0].CanCheck);
        Assert.Contains("Dependencies", Panel("active", category: false).Goals[0].TrackingNote);
        Assert.Contains("Background activity", Panel("active", investigate: false).Goals[0].TrackingNote);
        Assert.Contains("Background investigations", Panel("active", background: false).Goals[0].TrackingNote);
        foreach (var goal in new[] { Panel("paused").Goals[0], Panel("completed").Goals[0], Panel("active", background: false).Goals[0] })
        {
            Assert.Empty(goal.Progress);
            Assert.NotEmpty(goal.TrackingNote);
            Assert.True(goal.Steps[0].Inactive);
            Assert.False(goal.Steps[0].ShowCheck);
            Assert.DoesNotContain("Not published", goal.Steps[0].Detail);
        }
    }

    [Fact]
    public void GoalEditorPreservesManualStepsAndValidatesLimits()
    {
        var editor = new InsightGoalEditor(new("goal", "Ship", "active", [new("Write", true, "")], []));
        Assert.True(editor.Build()!.Steps[0].Done);
        editor.Steps[0].Label = "Publish";
        editor.State = 2;
        Assert.False(editor.Build()!.Steps[0].Done);
        Assert.Equal("completed", editor.Build()!.State);
        editor.Title = new string('a', 101);
        Assert.Null(editor.Build());
        editor.Title = "Complete";
        editor.Steps[0].Label = new string('a', 181);
        Assert.Null(editor.Build());
        editor.Steps.Clear();
        Assert.Null(editor.Build());
        for (var i = 0; i < 11; i++)
            editor.Steps.Add(new() { Label = "Step " + i });
        Assert.False(editor.CanAdd);
        Assert.Null(editor.Build());
    }
}
