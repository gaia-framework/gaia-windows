using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;
using GaiaDesktop.Shared.Services.Runs;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Tests;

public sealed partial class RunInspectorTests
{
    private static RunInspection TeamRun()
    {
        RunInspectionUsage lead = new(1, 0, 0, 9, 3, ReportedCostMicroUnits: 4);
        RunInspectionUsage first = new(1, 0, 0, 8, 2, ReportedCostMicroUnits: 0);
        RunInspectionUsage second = new(1, 0, 0, 7, 1, EstimatedCostMicroUnits: 6);
        RunInspectionUsage other = new(1, 1, 1, 2);
        RunInspectionUsage total = new(4, 1, 1, 26, 6, ReportedCostMicroUnits: 4, EstimatedCostMicroUnits: 6);
        return Snapshot("lead") with
        {
            Usage = lead,
            Tree = new([
                new("lead", "completed", Start, lead, Model: "Planner"),
                new("retry", "completed", Start.AddSeconds(4), second, "lead", "Second"),
                new("previous", "completed", Start, first, "lead", "First"),
                new("other", "completed", Start.AddSeconds(1), other, "lead"),
            ], total, false),
            Team = new("complete", 2, 2, 3, false,
                [
                    new("compare", "Analyst", "accepted", [], [
                        new(1, "previous", "completed", false, Start, Start.AddSeconds(3), "revise",
                            Start.AddSeconds(4), ReviewWaitMs: 1000, ApprovalWaitMs: 0),
                        new(2, "retry", "completed", true, Start.AddSeconds(4), Start.AddSeconds(7), "accept",
                            Start.AddSeconds(8), ReviewWaitMs: 1000, ApprovalWaitMs: 250),
                    ]),
                    new("check", "Reviewer", "accepted", ["compare"], [
                        new(1, "other", "completed", false, Start.AddSeconds(1), Start.AddSeconds(2)),
                    ], DependencyWaitMs: 450),
                ],
                [
                    new("previous", "other", Start.AddSeconds(1), "retrieved", Start.AddMilliseconds(1500)),
                    new("other", "previous", Start.AddSeconds(2), "unretrieved"),
                    new("unknown", "retry", Start.AddSeconds(4), "unknown"),
                ],
                [new("costMicroUnits", 120, 89, 31)], Start, Start.AddSeconds(8), 2),
        };
    }

    [Fact]
    public void TeamUsageSeparatesLeadWorkersAndRevisionsWithoutAddingHolds()
    {
        var run = new RunInspectionView(TeamRun());
        var team = Assert.IsType<TeamInspectionView>(run.Team);
        Assert.Equal("9 in / 3 out", run.Tokens);
        Assert.Equal("Complete · 2 of 2 accepted · 3 attempts", team.Summary);
        Assert.StartsWith("26 in / 6 out · 4 reported · 6 estimated", team.Totals);
        Assert.Contains("incomplete", team.Warning);
        Assert.Contains("no price", team.Warning);
        Assert.Equal("4", team.Usage.Single(fact => fact.Label == "Reported cost").Value);
        Assert.Equal("89 of 120 used", Assert.Single(team.Allowances).Subtitle);
        Assert.Equal("31 remaining", team.Allowances[0].Detail);
        Assert.Equal("Lead", team.Workers[0].Title);
        Assert.Equal("Task compare", team.Workers[1].Title);
        Assert.Equal("15 in / 3 out · 0 reported · 6 estimated", team.Workers[1].Detail);
        Assert.Equal(team.Workers[1].Detail, team.Assignments[0].Usage);
        Assert.StartsWith("Task total", team.Assignments[0].Summary);
        Assert.Empty(team.Assignments[1].Summary);
        Assert.Contains("Unpriced requests", team.Workers[2].Detail);
        Assert.Equal("Requested revisions", team.Workers[3].Title);
        Assert.Equal("7 in / 1 out · — reported · 6 estimated", team.Workers[3].Detail);
    }

    [Fact]
    public void WorkerOrdinalsKeepHistoricalRolesAcrossRevisionsAndGroupOnlyTheSameWorker()
    {
        var run = TeamRun();
        var plan = run.Team!;
        var original = plan.Assignments[0] with
        {
            Attempts = [
                plan.Assignments[0].Attempts[0] with { Worker = 1, Role = "Researcher" },
                plan.Assignments[0].Attempts[1] with { Worker = 2, Role = "Analyst" },
            ],
        };
        var followUp = plan.Assignments[1] with
        {
            Attempts = [plan.Assignments[1].Attempts[0] with { Worker = 2, Role = "Researcher" }],
        };
        var team = new RunInspectionView(run with
        {
            Team = plan with { Assignments = [original, followUp], Status = "active" },
        }).Team!;
        Assert.Equal("Worker 1 · Researcher", team.Workers[1].Title);
        Assert.Equal("8 in / 2 out · 0 reported · — estimated", team.Workers[1].Detail);
        Assert.Equal("Worker 2 · Analyst, Researcher", team.Workers[2].Title);
        Assert.Equal("2 attempts", team.Workers[2].Subtitle);
        Assert.StartsWith("9 in / 1 out · — reported · 6 estimated", team.Workers[2].Detail);
        Assert.StartsWith("Worker 1 · Researcher", team.Assignments[0].Attempts[0].Detail);
        Assert.StartsWith("Worker 2 · Analyst", team.Assignments[0].Attempts[1].Detail);
        Assert.Equal("Worker 1 · Researcher", team.Timeline[0].Detail);
        Assert.Contains("in progress", team.Warning);
    }

    [Fact]
    public void ReviewHistoryPreservesBoardOrderAcrossRepeatedDecisionsAndPreAssignmentReviews()
    {
        var run = TeamRun();
        var plan = run.Team!;
        var first = plan.Assignments[0] with
        {
            Reviews = [
                new("block", Start.AddMilliseconds(3010), "owner", 1),
                new("revise", Start.AddMilliseconds(3990), "lead", 1),
                new("accept", Start.AddSeconds(8), "lead", 2),
            ],
        };
        var withoutWorker = new TeamInspectionAssignment("defer", "Other", "abandoned", [], [],
            Reviews: [new("abandon", Start, "owner")]);
        var team = new RunInspectionView(run with
        {
            Team = plan with { Tasks = 3, Assignments = [first, plan.Assignments[1], withoutWorker] },
        }).Team!;

        var reviews = team.Assignments[0].Reviews;
        Assert.Equal(["Blocked the task", "Requested a revision", "Accepted the result"], reviews.Select(row => row.Title));
        Assert.Equal("You · Attempt 1", reviews[0].Subtitle);
        Assert.EndsWith(".010", reviews[0].Detail);
        Assert.Equal("Lead · Attempt 1", reviews[1].Subtitle);
        Assert.EndsWith(".990", reviews[1].Detail);
        Assert.Equal("Lead · Attempt 2", reviews[2].Subtitle);
        Assert.DoesNotContain("Requested a revision", team.Assignments[0].Attempts[0].Detail);
        Assert.False(team.Assignments[1].HasReviews);
        var early = Assert.Single(team.Assignments[2].Reviews);
        Assert.Equal("Abandoned the task", early.Title);
        Assert.Equal("You · Task review", early.Subtitle);
        Assert.False(early.CanInspect);
    }

    [Fact]
    public void AmbiguousAttemptsAreExcludedFromLinksTimelinesAndCosts()
    {
        var run = TeamRun();
        var plan = run.Team!;
        var first = plan.Assignments[0];
        var second = plan.Assignments[1] with
        {
            Attempts = [plan.Assignments[1].Attempts[0] with { ChildRunId = "retry" }],
        };
        var team = new RunInspectionView(run with
        {
            Team = plan with { Assignments = [first, second] },
        }).Team!;
        Assert.Contains("Partial", team.Warning);
        Assert.True(team.Assignments[0].Incomplete);
        Assert.Equal("previous", Assert.Single(team.Assignments[0].Attempts).RunId);
        Assert.Empty(team.Assignments[1].Attempts);
        Assert.Single(team.Timeline);
        Assert.Contains("Unknown attempt", team.Messages[2].Title);
        Assert.DoesNotContain(team.Workers, worker => worker.Title == "Requested revisions");
        Assert.Equal("8 in / 2 out · 0 reported · — estimated", team.Workers[1].Detail);

        var conflict = first with { Attempts = [first.Attempts[0], first.Attempts[1] with { Attempt = 1 }] };
        var duplicateNumber = new RunInspectionView(run with { Team = plan with { Assignments = [conflict] } }).Team!;
        Assert.Empty(duplicateNumber.Timeline);
        Assert.Empty(Assert.Single(duplicateNumber.Assignments).Attempts);
        Assert.Equal("Lead", Assert.Single(duplicateNumber.Workers).Title);
    }

    [Fact]
    public void OnlyUniqueChildrenOfTheSelectedParentSupplyUsageAndNavigation()
    {
        var run = TeamRun();
        var tree = run.Tree!;
        var invalid = tree with
        {
            Nodes = [tree.Nodes[0], tree.Nodes[1] with { ParentRunId = null }, tree.Nodes[2] with { ParentRunId = "other" },
                tree.Nodes[3], tree.Nodes[3]],
        };
        var team = new RunInspectionView(run with { Tree = invalid }).Team!;
        Assert.Contains("Partial", team.Warning);
        Assert.All(team.Assignments, assignment =>
        {
            Assert.Equal("Usage unavailable", assignment.Usage);
            Assert.All(assignment.Attempts, attempt => Assert.False(attempt.CanInspect));
        });
    }

    [Fact]
    public void AttemptsShareAnObservedTimeAxisAndHistoryUsesExactAttempts()
    {
        var team = new RunInspectionView(TeamRun()).Team!;
        Assert.Equal("8 s", team.Duration);
        Assert.Equal("2", team.Peak);
        Assert.Equal(0.375, team.Timeline[0].Length);
        Assert.Equal(0.125, team.Timeline[1].Leading);
        Assert.Equal(0.5, team.Timeline[2].Leading);
        var attempts = team.Assignments[0].Attempts;
        Assert.Equal("previous", attempts[0].RunId);
        Assert.Equal("Inspect child run · compare · Attempt 1", attempts[0].InspectLabel);
        Assert.DoesNotContain("Worker", attempts[0].Detail);
        Assert.Empty(team.Timeline[0].Detail);
        Assert.Contains("First", attempts[0].Subtitle);
        Assert.Contains("Requested a revision", attempts[0].Detail);
        Assert.Contains("Approval wait 0 ms", attempts[0].Detail);
        Assert.Equal("retry", attempts[1].RunId);
        Assert.Contains("Second", attempts[1].Subtitle);
        Assert.Contains("Revision", attempts[1].Title);
        Assert.Contains("First review wait 1 s", attempts[1].Detail);
        Assert.Contains("Depends on compare · Wait 450 ms", team.Assignments[1].Prerequisites);
        Assert.Equal("compare · Attempt 1 → check · Attempt 1", team.Messages[0].Title);
        Assert.Contains("500 ms", team.Messages[0].Detail);
        Assert.Contains(".500", team.Messages[0].Detail);
        Assert.Contains("without retrieval", team.Messages[1].Detail);
        Assert.Equal("Unknown attempt → compare · Attempt 2", team.Messages[2].Title);
        Assert.Equal("Retrieval unknown", team.Messages[2].Detail);
        Assert.Contains("1 retrieved", team.MessageSummary);
        Assert.Contains("1 unknown", team.MessageSummary);
    }

    [Fact]
    public void AClosedPlanCannotLeaveAnInboxPending()
    {
        var run = TeamRun();
        var plan = run.Team!;
        var team = new RunInspectionView(run with
        {
            Team = plan with { Messages = [
                plan.Messages[0] with { Status = "pending" },
                plan.Messages[1] with { Status = "pending" },
            ] },
        }).Team!;
        Assert.Equal("2 queued · 1 retrieved · 1 unretrieved", team.MessageSummary);
        Assert.Contains("Retrieved", team.Messages[0].Detail);
        Assert.Contains("without retrieval", team.Messages[1].Detail);
    }

    [Fact]
    public void PartialRecordsDoNotGuessAtWorkersOrTimestamps()
    {
        var run = TeamRun();
        var plan = run.Team! with
        {
            StartedAt = null,
            FinishedAt = null,
            PeakConcurrentAttempts = null,
            Partial = true,
            Assignments = [new("compare", "Analyst", "running", [], [
                new(2, "unavailable", "running", true, PendingApproval: true),
                new(3, "lead", "running", false),
            ])],
        };
        var team = new RunInspectionView(run with { Team = plan }).Team!;
        Assert.Contains("Partial", team.Warning);
        Assert.Equal("—", team.Duration);
        Assert.Equal("—", team.Peak);
        Assert.All(team.Timeline, row => Assert.Equal(0, row.Length));
        var task = Assert.Single(team.Assignments);
        Assert.Equal("Usage unavailable", task.Usage);
        Assert.All(task.Attempts, row => Assert.False(row.CanInspect));
        Assert.Contains("Approval pending", task.Attempts[0].Detail);
        Assert.Contains("First review wait —", task.Attempts[0].Detail);

        var empty = new RunInspectionView(run with { Team = plan with { Assignments = [] }, Tree = null }).Team!;
        Assert.False(empty.HasTimeline);
        Assert.Empty(empty.Usage);
        Assert.Contains("Combined usage unavailable", empty.Warning);
        Assert.Null(new RunInspectionView(Snapshot("old")).Team);
    }

    [Fact]
    public async Task ConversationTeamTurnNavigatesToPreviousAttemptAndBackWithoutBoardReads()
    {
        var owner = new Owner();
        var page = Page("lead");
        page = page with { Turns = [page.Turns[0] with { Team = new("complete", 2, 2, 3) }] };
        var client = owner.Client(request => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/runs/experience/config" => Config,
            "/runs/conversations/chat/inspection" => JsonSerializer.Serialize(page, GaiaJson.Options),
            "/runs/lead/inspection" => JsonSerializer.Serialize(TeamRun(), GaiaJson.Options),
            "/runs/previous/inspection" => JsonSerializer.Serialize(Snapshot("previous"), GaiaJson.Options),
            _ => throw new InvalidOperationException("Unexpected request"),
        }));

        using var service = new RunExperienceService(client, owner, owner);
        using var vm = new RunInspectorViewModel(client, service);
        await vm.InitializeAsync();
        await vm.OpenConversationAsync("chat");
        var conversation = vm.Conversation!;
        var turn = Assert.Single(conversation.Turns);
        Assert.Contains("Agent team · Complete · 2 of 2 accepted · 3 attempts", turn.AccessibleName);
        await vm.InspectTurnAsync(turn.RunId);
        await vm.InspectChildAsync(vm.Snapshot!.Team!.Assignments[0].Attempts[0].RunId!);
        Assert.Equal("previous", vm.Snapshot?.Source.RunId);
        Assert.Null(vm.Snapshot?.Team);
        await vm.BackCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Snapshot?.Team);
        await vm.BackCommand.ExecuteAsync(null);
        Assert.Same(conversation, vm.Conversation);
        Assert.True(vm.IsConversation);
    }
}
