using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.ViewModels.Code;

namespace GaiaDesktop.Tests.Code;

public sealed class CodePageViewModelTests
{
    private static readonly CodeSession Running = new("one", "Fix dates", "Calendar", "develop",
        "Docker", "qa", "running", 2, DateTimeOffset.UtcNow);

    private static readonly CodeSession Done = Running with { State = "review", Version = 3 };

    [Fact]
    public void TaskLabelsIdentifyPendingInputAcrossChatListAndDetail()
    {
        var question = Running with { Question = new("q", "Which branch?", []) };
        var approval = Running with { Approval = new("a", "Read file", Running.UpdatedAt, []) };
        Assert.Equal("Question to answer", CodeSessionChoice.Status(question));
        Assert.Equal("Approval needed", CodeSessionChoice.Status(approval));
        Assert.Equal("Ready for review", CodeSessionChoice.Status(Done));
        Assert.Equal("", CodeSessionChoice.Status(null));
        var item = new CodeSessionChoice(Done, "Calendar", Done.StateLabel);
        Assert.Equal($"{Done.UpdatedAt.ToLocalTime():g}", item.Updated);
        Assert.Contains(item.Updated, item.Description);
    }

    [Fact]
    public async Task SessionPickerKeepsPendingStatusWithoutTheQuestionOrApprovalPayload()
    {
        var question = Running with { Question = new("q", "Which branch?", []) };
        var approval = Running with { Version = 3, Approval = new("a", "Read file", Running.UpdatedAt, []) };
        using var peer = new Peer(question, approval, Done with { Version = 4 });
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync(Running.Id, default));
        Assert.Null(Assert.Single(vm.Sessions).Question);
        Assert.Equal("Question to answer", Assert.Single(vm.Choices("question")).TaskStatus);

        await vm.PollAsync(default);
        Assert.Null(Assert.Single(vm.Sessions).Approval);
        Assert.Equal("Approval needed", Assert.Single(vm.Choices("approval")).TaskStatus);
        vm.NewSession();
        Assert.Equal("Approval needed", Assert.Single(vm.Choices()).TaskStatus);
        Assert.True(await vm.OpenAsync(Running.Id, default));
        Assert.Equal("Ready for review", Assert.Single(vm.Choices()).TaskStatus);
    }

    [Fact]
    public void ReviewHeadingDistinguishesPartialResultsAndUnreportedChecks()
    {
        var review = new CodeReview("revision", null, false, null);
        Assert.Equal("", CodePageViewModel.ReviewHeading(null));
        Assert.Equal("Review changes", CodePageViewModel.ReviewHeading(review));
        review = review with { Files = [new("one", "added")], Checks = [new("lint", "passed", null)] };
        Assert.Equal("1 changed file · 1 check passed", CodePageViewModel.ReviewHeading(review));
        review = review with
        {
            Files = [new("one", "added"), new("two", "modified")],
            Checks = [new("lint", "passed", null), new("build", "failed", null), new("tests", "skipped", null)],
            Truncated = true
        };
        Assert.Equal("2 changed files · 1 of 3 checks passed · Partial", CodePageViewModel.ReviewHeading(review));
    }

    [Fact]
    public async Task ChatRemainsUnboundUntilAnExplicitChoice()
    {
        var chat = Done with { ChatOnly = true, TargetId = "@chat", SuggestedTargetId = "calendar" };
        using var peer = new Peer(chat, chat with { Version = 4 }, Done with { Version = 5 })
            { Optional = true, CustomBranches = true };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.SendAsync(null, "Plan this", default));
        Assert.True(await vm.SendAsync(null, "More detail", default));
        Assert.False(await vm.SendAsync("unknown", "Implement", default));
        Assert.True(await vm.SendAsync("calendar", "Implement", null, null, "feature/calendar", default));

        using var first = JsonDocument.Parse(peer.Writes[0]);
        using var last = JsonDocument.Parse(peer.Writes[2]);
        Assert.True(first.RootElement.GetProperty("chatOnly").GetBoolean());
        Assert.DoesNotContain("targetId", peer.Writes[0]);
        Assert.DoesNotContain("targetId", peer.Writes[1]);
        Assert.Equal("calendar", last.RootElement.GetProperty("targetId").GetString());
        Assert.Equal(4, last.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("feature/calendar", last.RootElement.GetProperty("branchName").GetString());
    }

    private static CodeSession Draft => Done with
    {
        Branch = "feature/Calendar",
        TargetId = "calendar",
        Github = true,
        GithubActions = ["ready"],
        Destination = "owner/calendar",
        PullRequest = "https://github.com/owner/calendar/pull/3",
        PullRequestReady = false,
        CommitSha = "abc123",
        Pushed = "abc123",
        CommitRevision = "r3",
        Review = new CodeReview("r3", "", false, [new("Tests", "passed", "ok")])
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BranchChoiceOnlyAppliesToNewTasksAndChangesTheRetryKey(bool local)
    {
        using var peer = new Peer(new HttpRequestException(), new HttpRequestException(), Done)
            { CustomBranches = true, Local = local };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));

        Task<bool> Send(string branch) => vm.SendAsync("calendar", "Fix dates", null, null, branch, default);
        Assert.False(await Send("Develop"));
        Assert.False(await Send("feature/bad name"));
        Assert.Empty(peer.Writes);
        Assert.False(await Send("feature/first"));
        Assert.False(await Send("feature/first"));
        Assert.True(await Send("feature/second"));
        Assert.False(await Send("feature/follow-up"));
        Assert.Equal(3, peer.Writes.Count);
        Assert.Equal(peer.Writes[0], peer.Writes[1]);
        using var first = JsonDocument.Parse(peer.Writes[0]);
        using var second = JsonDocument.Parse(peer.Writes[2]);
        Assert.Equal("feature/second", second.RootElement.GetProperty("branchName").GetString());
        Assert.NotEqual(first.RootElement.GetProperty("requestId").GetGuid(), second.RootElement.GetProperty("requestId").GetGuid());
    }

    [Fact]
    public async Task OlderServerRequiresClearingAnExplicitBranch()
    {
        using var peer = new Peer(Done);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.False(await vm.SendAsync("calendar", "Fix dates", null, null, "feature/day", default));
        Assert.True(await vm.SendAsync("calendar", "Fix dates", default));
        using var write = JsonDocument.Parse(Assert.Single(peer.Writes));
        Assert.False(write.RootElement.TryGetProperty("branchName", out _));
    }

    [Fact]
    public async Task ReadyAndMergeRequireDistinctApprovalsForTheCurrentReview()
    {
        var ready = Draft with { Version = 4, PullRequestReady = true, GithubActions = ["merge"] };
        using var peer = new Peer(Draft, ready, ready with { Version = 5, MergedSha = "abc456" })
            { Actions = ["push", "draft", "ready", "merge"] };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        var draft = Assert.IsType<CodeSession>(vm.Detail);
        Assert.False(vm.Allows("merge"));
        Assert.True(vm.Allows("ready"));
        Assert.False(await vm.ActAsync(draft, "ready", draft.Branch, null, null, default));
        Assert.True(await vm.ActAsync(draft, "ready", null, null, null, default));
        Assert.Single(peer.Writes);

        var session = Assert.IsType<CodeSession>(vm.Detail);
        var confirmation = new CodePublication(session, "merge", "develop");
        Assert.Contains(session.CommitSha!, confirmation.Details);
        Assert.Contains(session.Destination!, confirmation.Details);
        Assert.Contains("develop", confirmation.Details);
        Assert.Contains(session.PullRequest!, confirmation.Details);
        Assert.Contains(session.Branch, confirmation.InputLabel);
        Assert.False(confirmation.CanConfirm(null));
        Assert.False(confirmation.CanConfirm("feature/calendar"));
        Assert.True(confirmation.CanConfirm(session.Branch));
        Assert.False(await vm.ActAsync(draft, "merge", session.Branch, null, null, default));
        Assert.False(await vm.ActAsync(session, "merge", "feature/calendar", null, null, default));
        Assert.True(await vm.ActAsync(session, "merge", session.Branch, null, null, default));
        Assert.Equal(2, peer.Writes.Count);
        Assert.False(vm.Allows("merge"));
        using var sent = JsonDocument.Parse(peer.Writes[1]);
        Assert.Equal("merge", sent.RootElement.GetProperty("action").GetString());
        Assert.Equal(session.Branch, sent.RootElement.GetProperty("body").GetString());
        Assert.Equal(4, sent.RootElement.GetProperty("version").GetInt64());
        Assert.Equal("r3", sent.RootElement.GetProperty("revision").GetString());
    }

    [Fact]
    public async Task ReviewUsesSelectedBaseAndOnlyDirectFollowUpsCarryTheDisplayedHead()
    {
        var selected = Draft with { BaseBranch = "stable" };
        var confirmation = new CodePublication(selected, "ready", "develop");
        Assert.Contains("Base branch  stable", confirmation.Details);
        Assert.DoesNotContain("develop", confirmation.Details);

        var active = selected with { State = "running", Version = 4, Attempt = "active" };
        using var peer = new Peer(selected, active, active with { Version = 5, QueuedPrompt = "Run checks" });
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync(selected.Id, default));
        Assert.True(await vm.SendAsync(null, "Review the PR", default));
        Assert.True(await vm.SendAsync(null, "Run checks", default));

        using var direct = JsonDocument.Parse(peer.Writes[0]);
        using var queued = JsonDocument.Parse(peer.Writes[1]);
        Assert.Equal(selected.Pushed, direct.RootElement.GetProperty("githubHead").GetString());
        Assert.False(queued.RootElement.TryGetProperty("githubHead", out _));
    }

    [Fact]
    public async Task ServerGrantAndCurrentLocalCheckoutAreBothRequired()
    {
        using var peer = new Peer(Draft with { GithubActions = [] }, Draft, new { current = false, version = 3 })
            { Local = true, Actions = ["ready"] };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        Assert.False(vm.Allows("ready"));
        Assert.True(await vm.OpenAsync("one", default));
        Assert.True(vm.Allows("ready"));
        Assert.True(await vm.VerifyWorkspaceAsync(default));
        Assert.False(vm.Allows("ready"));
        Assert.False(await vm.ActAsync(vm.Detail!, "ready", null, null, null, default));
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task FollowsLatestSnapshotAndTreatsUnknownStatesAsReadOnly()
    {
        using var peer = new Peer(Running, Done, Done, Running, Done with { Version = 4, State = "new-state" });
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        Assert.True(vm.CanStop);
        Assert.True(await vm.OpenAsync("one", default));
        Assert.True(vm.CanSend);
        Assert.True(await vm.OpenAsync("one", default));
        Assert.False(await vm.OpenAsync("one", default));
        Assert.Equal(Done, Assert.Single(vm.Sessions));
        Assert.Equal(Done, vm.Detail);
        Assert.True(await vm.OpenAsync("one", default));
        Assert.False(vm.CanSend);
        Assert.False(vm.CanStop);
    }

    [Fact]
    public async Task LinkedTaskStopsTheObservedAttemptThenContinuesFromTheStoppedVersion()
    {
        const string prompt = "Run the tests";
        var active = Running with { Origin = "chat", Attempt = "first" };
        var stopped = active with { State = "stopped", Version = 3, Attempt = null };
        var resumed = active with { Version = 4, Attempt = "second" };
        var complete = Done with
        {
            Origin = active.Origin,
            Version = 5,
            Review = new("revision", "updated dates", false, [new("test", "passed", "1 passed")])
        };
        using var peer = new Peer(active, stopped, resumed, complete);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync(active.Id, default));
        Assert.True(await vm.StopAsync(default));
        Assert.False(await vm.StopAsync(default));

        Assert.True(await vm.SendAsync(null, prompt, default));
        Assert.Equal(["/code/sessions/one/stop", "/code/sessions/one/turns"], peer.WritePaths);
        var stop = JsonSerializer.Deserialize<JsonElement>(peer.Writes[0]);
        var followUp = JsonSerializer.Deserialize<JsonElement>(peer.Writes[1]);
        Assert.Equal(active.Attempt, stop.GetProperty("attempt").GetString());
        Assert.Equal(active.Version, stop.GetProperty("version").GetInt64());
        Assert.Equal(stopped.Version, followUp.GetProperty("version").GetInt64());
        Assert.Equal(prompt, followUp.GetProperty("prompt").GetString());
        Assert.False(followUp.TryGetProperty("attempt", out _));
        Assert.NotEqual(stop.GetProperty("requestId").GetGuid(), followUp.GetProperty("requestId").GetGuid());

        Assert.True(await vm.OpenAsync(active.Id, default));
        Assert.Equal(active.Origin, vm.Detail?.Origin);
        var result = Assert.IsType<CodeReview>(vm.Detail?.Review);
        Assert.Equal(complete.Review?.Diff, result.Diff);
        Assert.Equal("1 passed", Assert.Single(result.Checks!).Output);
        Assert.Null(Assert.Single(vm.Sessions).Review);
    }

    [Fact]
    public async Task ReviewOnlyAccessBlocksStopAndFollowUpWithoutHidingResults()
    {
        var review = Done with { Review = new("revision", "reviewable change", false, null) };
        using var peer = new Peer(Running, review) { CanCreate = false };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync(Running.Id, default));
        Assert.False(await vm.StopAsync(default));
        Assert.True(await vm.OpenAsync(review.Id, default));
        Assert.Equal(review.Review.Diff, vm.Detail?.Review?.Diff);
        Assert.False(await vm.SendAsync(null, "Retry", default));
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task SearchingTasksFiltersTitlesAndMetadataWithoutChangingTheActiveTask()
    {
        using var peer = new Peer(Done);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));

        foreach (var search in new[] { "   ", "  fix DATES ", "CALENDAR", "devElop", "dock", "review" })
            Assert.Equal(Done, Assert.Single(vm.Choices(search)).Session);

        Assert.Empty(vm.Choices("other host"));
        Assert.Equal(Done, vm.Detail);
        var choice = Assert.Single(vm.Choices());
        Assert.Equal(Done, choice.Session);
        Assert.Equal("Calendar · Docker", choice.TaskLocation);
        Assert.Equal(Done.StateLabel, choice.TaskStatus);
        Assert.Contains(Done.Branch, choice.Description);
        Assert.Contains(Done.Title, choice.Description);
    }

    [Fact]
    public async Task SwitchingTasksDoesNotKeepConversationDetailsInTheSessionList()
    {
        var task = Done with { History = [new CodeTurn("Fix dates", "Done")], Message = "Done" };
        using var peer = new Peer(task);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);

        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        Assert.Equal("Fix dates", Assert.Single(vm.Detail!.History!).Prompt);

        vm.NewSession();
        Assert.Null(vm.Detail);
        Assert.Equal(Done, Assert.Single(vm.Sessions));
    }

    [Fact]
    public async Task RetriesWithSameKeyAndHidesDeniedDetails()
    {
        using var peer = new Peer(new HttpRequestException(), Running, HttpStatusCode.Forbidden);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.False(await vm.SendAsync("unknown", "Fix dates", default));
        Assert.False(await vm.SendAsync("calendar", "Fix dates", default));
        Assert.True(await vm.SendAsync("calendar", "Fix dates", default));
        Assert.Equal(peer.Writes[0], peer.Writes[1]);
        Assert.False(await vm.StopAsync(default));
        Assert.Empty(vm.Sessions);
        Assert.Null(vm.Detail);
        Assert.False(vm.CanSend);
        Assert.False(vm.CanStop);
    }

    [Fact]
    public async Task SelectsOnlyAnAdvertisedModelAndSeparatesRetries()
    {
        using var peer = new Peer(new HttpRequestException(), Running);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.Equal("default", vm.Access?.SelectModel(null));
        Assert.False(await vm.SendAsync("calendar", "Fix dates", "other", default));
        Assert.Empty(peer.Writes);
        Assert.False(await vm.SendAsync("calendar", "Fix dates", "alternate", default));
        Assert.True(await vm.SendAsync("calendar", "Fix dates", "default", default));
        using var first = JsonDocument.Parse(peer.Writes[0]);
        using var second = JsonDocument.Parse(peer.Writes[1]);
        Assert.Equal("alternate", first.RootElement.GetProperty("model").GetString());
        Assert.Equal("default", second.RootElement.GetProperty("model").GetString());
        Assert.NotEqual(first.RootElement.GetProperty("requestId").GetGuid(), second.RootElement.GetProperty("requestId").GetGuid());
    }

    [Fact]
    public void ShowsOnlyPublicReasoningAndTracksDisclosureAndTurnIdentity()
    {
        var time = DateTimeOffset.UtcNow;
        var turn = new CodeTurn("Fix dates", "Complete")
        {
            Activity = new("run1", time, "completed",
            [
                new("internal", "Never display", time),
                new("reasoning", "First", time),
                new("reasoning", " ", time),
                new("tool", "Checked", time),
                new("reasoning", "Second", time)
            ])
        };
        var row = new CodeTurnSummary(turn);
        Assert.Equal("Show reasoning (2)", row.DisclosureLabel);
        Assert.Equal("\uE76C", row.DisclosureChevron);
        Assert.Null(row.VisibleSummaries);
        row.ToggleCommand.Execute(null);
        Assert.Equal("Hide reasoning (2)", row.DisclosureLabel);
        Assert.Equal("\uE70D", row.DisclosureChevron);
        Assert.Equal(["First", "Second"], Assert.IsType<string[]>(row.VisibleSummaries));
        Assert.True(row.Matches(turn with { Activity = turn.Activity with { Entries = [.. turn.Activity.Entries] } }));
        Assert.False(row.Matches(turn with { Activity = turn.Activity with { Id = "run2" } }));
        row.ToggleCommand.Execute(null);
        Assert.Null(row.VisibleSummaries);
        Assert.False(new CodeTurnSummary(turn with { Activity = null }).HasSummaries);
    }

    [Fact]
    public void EffortLabelsUseTheHistoricalModelAndLevel()
    {
        var turn = new CodeTurn("Fix dates", "Done", "alternate") { ReasoningEffort = "xhigh" };
        Assert.Equal("alternate  ·  Extra high reasoning", new CodeTurnSummary(turn).ModelDescription);
        Assert.Equal("Reasoning off", CodeEffortOption.Describe(null, "none"));
        Assert.Equal("default", CodeEffortOption.Describe("default", null));
    }

    [Fact]
    public async Task NewSessionFiltersEffortsByModelAndSeparatesRetries()
    {
        using var peer = new Peer(new HttpRequestException(), new HttpRequestException(), Running)
        {
            Efforts = new() { ["default"] = ["low", "high"], ["alternate"] = ["xhigh"] }
        };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        vm.RefreshReasoning("alternate");
        Assert.Equal(["Auto", "Extra high"], vm.Reasoning.Options.Select(item => item.Label));
        vm.Reasoning.Select(new("xhigh"));
        vm.RefreshReasoning("default");
        Assert.Null(vm.Reasoning.Selection!.Level);
        Assert.False(await vm.SendAsync("calendar", "Fix dates", "default", new("xhigh"), default));
        Assert.Empty(peer.Writes);

        vm.RefreshReasoning("alternate");
        Assert.Equal("xhigh", vm.Reasoning.Selection!.Level);
        Assert.False(await vm.SendAsync("calendar", "Fix dates", "alternate", vm.Reasoning.Selection, default));
        Assert.False(await vm.SendAsync("calendar", "Fix dates", "alternate", vm.Reasoning.Selection, default));
        Assert.Equal(peer.Writes[0], peer.Writes[1]);
        vm.Reasoning.Select(new(null));
        Assert.True(await vm.SendAsync("calendar", "Fix dates", "alternate", vm.Reasoning.Selection, default));
        using var first = JsonDocument.Parse(peer.Writes[0]);
        using var final = JsonDocument.Parse(peer.Writes[2]);
        Assert.Equal("xhigh", first.RootElement.GetProperty("reasoningEffort").GetString());
        Assert.False(final.RootElement.TryGetProperty("reasoningEffort", out _));
        Assert.NotEqual(first.RootElement.GetProperty("requestId").GetGuid(), final.RootElement.GetProperty("requestId").GetGuid());
    }

    [Fact]
    public async Task FixedModelCanSetReasoningWithoutSendingModelAndHidesItOnLegacyServers()
    {
        using var peer = new Peer(Running)
        {
            Models = null,
            Efforts = new() { ["default"] = ["none", "low"] }
        };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.False(vm.Access!.CanChooseModel(null));
        vm.RefreshReasoning(null);
        Assert.Equal(["Auto", "Off", "Low"], vm.Reasoning.Options.Select(item => item.Label));
        vm.Reasoning.Select(new("low"));
        var prior = vm.Reasoning.Selection;
        peer.Efforts = null;
        Assert.True(await vm.RefreshAsync(default));
        vm.RefreshReasoning(null);
        Assert.Empty(vm.Reasoning.Options);
        Assert.Null(vm.Reasoning.Selection);
        Assert.False(await vm.SendAsync("calendar", "Fix dates", null, prior, default));

        peer.Efforts = new() { ["default"] = ["none"] };
        Assert.True(await vm.RefreshAsync(default));
        vm.RefreshReasoning(null);
        Assert.Null(vm.Reasoning.Selection!.Level);
        vm.Reasoning.Select(new("none"));
        Assert.True(await vm.SendAsync("calendar", "Fix dates", null, vm.Reasoning.Selection, default));
        using var request = JsonDocument.Parse(Assert.Single(peer.Writes));
        Assert.False(request.RootElement.TryGetProperty("model", out _));
        Assert.Equal("none", request.RootElement.GetProperty("reasoningEffort").GetString());
    }

    [Fact]
    public async Task ClearingEffortAndQueueingAnotherModelKeepTheirOwnChoices()
    {
        var current = Done with { Model = "default", ReasoningEffort = "high" };
        var active = Running with { Model = "default", Attempt = "active", Version = 5 };
        var queued = active with { QueuedPrompt = "Review", QueuedReasoningEffort = "xhigh", Version = 7 };
        using var peer = new Peer(current, active, active with { Version = 6 }, queued)
        {
            TurnModels = true,
            Efforts = new() { ["default"] = ["low", "high"], ["alternate"] = ["xhigh"] }
        };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        vm.RefreshReasoning("default");
        Assert.Equal("high", vm.Reasoning.Selection!.Level);
        vm.Reasoning.Select(new(null));
        Assert.True(await vm.SendAsync(null, "Update", "default", vm.Reasoning.Selection, default));
        vm.RefreshReasoning("alternate");
        vm.Reasoning.Select(new("xhigh"));
        await vm.PollAsync(default);
        vm.RefreshReasoning("alternate");
        Assert.Equal("xhigh", vm.Reasoning.Selection!.Level);
        Assert.True(await vm.SendAsync(null, "Review", "alternate", vm.Reasoning.Selection, default));
        using var first = JsonDocument.Parse(peer.Writes[0]);
        using var next = JsonDocument.Parse(peer.Writes[1]);
        Assert.Equal(JsonValueKind.Null, first.RootElement.GetProperty("reasoningEffort").ValueKind);
        Assert.Equal("active", next.RootElement.GetProperty("attempt").GetString());
        Assert.Equal("xhigh", next.RootElement.GetProperty("reasoningEffort").GetString());
        Assert.Equal("xhigh", vm.Detail?.QueuedReasoningEffort);
    }

    [Fact]
    public async Task StopConflictRefreshesWithoutReplayingTheAction()
    {
        using var peer = new Peer(Running with { Attempt = "original" }, HttpStatusCode.Conflict, Done);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        Assert.False(await vm.StopAsync(default));
        Assert.Equal(Done, vm.Detail);
        using var request = JsonDocument.Parse(Assert.Single(peer.Writes));
        Assert.Equal("original", request.RootElement.GetProperty("attempt").GetString());
        Assert.Contains("changed", vm.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChangingServerPreventsSubmissionAndClosingClearsState()
    {
        using var peer = new Peer(Running);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        peer.ApiBaseUrl = "https://other.invalid";
        Assert.False(await vm.StopAsync(default));
        Assert.Empty(peer.Writes);
        vm.Close();
        Assert.Null(vm.Access);
        Assert.Null(vm.Detail);
        Assert.Empty(vm.Sessions);
    }

    [Fact]
    public async Task RejectsUnadvertisedAndStaleActionsAndExpiredPairings()
    {
        var first = Done with { Review = new("first", "", false, []) };
        var second = Done with { Version = 4, Review = new("second", "", false, []) };
        using var peer = new Peer(first, second, new CodePairing("expired", DateTimeOffset.UtcNow.AddMinutes(-1)));
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        var reviewed = Assert.IsType<CodeSession>(vm.Detail);
        Assert.True(vm.Allows("rerun"));
        Assert.False(vm.Allows("commit"));
        Assert.True(await vm.OpenAsync("one", default));
        Assert.False(await vm.ActAsync(reviewed, "rerun", null, null, null, default));
        Assert.Empty(peer.Writes);
        Assert.Null(await vm.PairAsync(default));
        Assert.Single(peer.Writes);
    }

    [Fact]
    public async Task SelectedFollowUpModelStaysBoundToTheActiveAttempt()
    {
        var active = Running with { Attempt = "active", Version = 5 };
        using var peer = new Peer(Done, active, active with { QueuedPrompt = "check", Version = 6 }) { TurnModels = true };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        Assert.False(await vm.SendAsync(null, "Work", "unknown", default));
        Assert.True(await vm.SendAsync(null, "Work", "alternate", default));
        Assert.True(await vm.SendAsync(null, "check", "default", default));
        Assert.False(vm.CanCompose);
        Assert.Equal(2, peer.Writes.Count);
        using var first = JsonDocument.Parse(peer.Writes[0]);
        using var second = JsonDocument.Parse(peer.Writes[1]);
        Assert.Equal("alternate", first.RootElement.GetProperty("model").GetString());
        Assert.False(first.RootElement.TryGetProperty("attempt", out _));
        Assert.Equal("active", second.RootElement.GetProperty("attempt").GetString());
        Assert.Equal("default", second.RootElement.GetProperty("model").GetString());
    }

    [Fact]
    public async Task LegacyFollowUpAndPollingPreserveExistingSessionModel()
    {
        using var peer = new Peer(Running, Done, Done with { Version = 4 });
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        await vm.PollAsync(default);
        Assert.Equal(Done, vm.Detail);
        Assert.False(await vm.SendAsync(null, "work", "alternate", default));
        Assert.True(await vm.SendAsync(null, "work", null, default));
        Assert.DoesNotContain("model", Assert.Single(peer.Writes));
    }

    [Fact]
    public async Task PollingLosesAccessWhenTheTransportRejectsTheSession()
    {
        var revoked = new HttpRequestException("Session revoked", null, HttpStatusCode.Unauthorized);
        using var peer = new Peer(Running, revoked);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));

        await vm.PollAsync(default);

        Assert.Null(vm.Detail);
        Assert.Empty(vm.Sessions);
        Assert.False(vm.ShouldPoll);
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task RetryClearsWarningEvenWhenStatusHasNotChanged()
    {
        using var peer = new Peer(Running, HttpStatusCode.ServiceUnavailable, Running);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        await vm.PollAsync(default);
        Assert.Contains("Retrying", vm.Notice);
        await vm.PollAsync(default);
        Assert.Null(vm.Notice);
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task LocalApprovalRequiresAnAvailableAndCurrentWorktree()
    {
        var review = Done with
        {
            TargetId = "calendar",
            Review = new CodeReview("r", "", false, [new("Tests", "passed", "ok")])
        };
        using var peer = new Peer(review, new { current = false, version = 3 }, HttpStatusCode.ServiceUnavailable,
            new { current = true, version = 2 }, new { current = true, version = 3 })
        { Local = true };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        await vm.VerifyWorkspaceAsync(default);
        Assert.Contains("changed", vm.WorkspaceNotice);
        Assert.False(vm.Allows("commit"));
        Assert.True(vm.Allows("rerun"));
        await vm.VerifyWorkspaceAsync(default);
        Assert.Contains("unavailable", vm.WorkspaceNotice);
        Assert.False(vm.Allows("commit"));
        Assert.True(vm.ShouldPoll);
        await vm.PollAsync(default);
        Assert.False(vm.ShouldPoll);
        Assert.False(vm.Allows("commit"));
        await vm.VerifyWorkspaceAsync(default);
        Assert.Null(vm.WorkspaceNotice);
        Assert.True(vm.Allows("commit"));
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task InterruptedRefreshPreservesCurrentSessionUntilAnExplicitDenial()
    {
        using var peer = new Peer(Done);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        peer.Failure = HttpStatusCode.ServiceUnavailable;
        Assert.False(await vm.RefreshAsync(default));
        Assert.Equal(Done, vm.Detail);
        peer.Failure = HttpStatusCode.Forbidden;
        Assert.False(await vm.RefreshAsync(default));
        Assert.Null(vm.Detail);
        Assert.Null(vm.Access);
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task OnlyAuthorizedRoutineHistoryCanOpenOutsideTheSessionList()
    {
        var reviewed = Done with { Id = "past" };
        var item = new CodeRoutine("lint", "Run checks", "calendar", "", "checks", "Tests", "rev",
            RecentRuns: [new("past", "review", DateTimeOffset.UtcNow, "failed")]);
        var hidden = item with
        {
            Id = "private",
            TargetId = "unavailable",
            RecentRuns = [new("private", "review", DateTimeOffset.UtcNow, "passed")]
        };
        using var peer = new Peer(new CodeRoutineList([item, hidden]), reviewed) { Routines = true };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.False(await vm.OpenAsync("past", default));
        Assert.True(await vm.LoadRoutinesAsync(default));
        Assert.False(await vm.OpenAsync("private", default));
        Assert.True(await vm.OpenAsync("past", default));
        Assert.Equal(reviewed, vm.Detail);
        Assert.Contains(vm.Sessions, entry => entry.Id == "past");
    }

    [Fact]
    public async Task WaitingRoutineCannotStartUntilItsPrerequisitePasses()
    {
        var waiting = new CodeRoutine("lint", "Run checks", "calendar", "", "checks", "Check tests", "a1")
            { RequiresPassing = "build" };
        var ready = waiting with { PrerequisiteMet = true };
        using var peer = new Peer(new CodeRoutineList([waiting]), new CodeRoutineList([ready]), Running)
            { Routines = true };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.LoadRoutinesAsync(default));
        Assert.False(await vm.RunRoutineAsync(Assert.Single(vm.Routines), default));
        Assert.Empty(peer.Writes);

        Assert.True(await vm.LoadRoutinesAsync(default));
        Assert.True(await vm.RunRoutineAsync(Assert.Single(vm.Routines), default));
        Assert.Single(peer.Writes);
    }

    [Fact]
    public async Task OnlyListedRoutinesCanBeConfirmedAndSchedulesRespectBounds()
    {
        var item = new CodeRoutine("lint", "Run checks", "calendar", "", "checks", "Check tests", "a1");
        var other = item with { Id = "private", TargetId = "other" };
        var scope = new CodeRoutineList([item, other]);
        var active = item with { Schedule = new CodeSchedule("slot", DateTimeOffset.UtcNow.AddHours(2), 2, 120) };
        using var peer = new Peer(scope, new CodeRoutineList([active]), scope, Running) { Routines = true };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.False(await vm.RunRoutineAsync(item, default));
        Assert.True(await vm.LoadRoutinesAsync(default));
        Assert.Equal(item, Assert.Single(vm.Routines));
        Assert.False(await vm.RunRoutineAsync(other, default));
        Assert.False(await vm.RunRoutineAsync(item with { Prompt = "tampered" }, default));
        Assert.False(await vm.ChangeScheduleAsync(item, null, null, default));
        Assert.False(await vm.ChangeScheduleAsync(item, 60, 31, default));
        Assert.True(await vm.ChangeScheduleAsync(item, 120, 2, default));
        Assert.Equal(active, Assert.Single(vm.Routines));
        Assert.False(await vm.ChangeScheduleAsync(item, 60, 1, default));
        Assert.True(await vm.ChangeScheduleAsync(active, null, null, default));
        Assert.True(await vm.RunRoutineAsync(item, default));
        Assert.Equal(Running, vm.Detail);
        Assert.Equal(3, peer.Writes.Count);
        vm.Close();
        Assert.Empty(vm.Routines);
        Assert.False(await vm.RunRoutineAsync(item, default));
    }

    [Fact]
    public async Task AmbiguousRoutineFailureRetriesWithSameKeyAndHostedChecksAreReadOnly()
    {
        var item = new CodeRoutine("review", "Review", "calendar", "luna", "review", "Review tests", "r1");
        var published = Done with { Github = true, Pushed = "a1" };
        using var peer = new Peer(new CodeRoutineList([item]), new HttpRequestException(), published,
            new CodeCiReport("a1", "pending", [], false))
        { Routines = true };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.Null(await vm.HostedChecksAsync(default));
        Assert.True(await vm.LoadRoutinesAsync(default));
        Assert.False(await vm.RunRoutineAsync(item, default));
        Assert.True(await vm.RunRoutineAsync(item, default));
        var ci = await vm.HostedChecksAsync(default);
        Assert.Equal("pending", ci?.State);
        Assert.Equal(published, vm.Detail);
        Assert.Equal(2, peer.Writes.Count);
        Assert.Equal(peer.Writes[0], peer.Writes[1]);
    }

    [Fact]
    public async Task DevicesListDoesNotRequireIssuingANewPairingAndRejectsAccountSwitch()
    {
        var device = new CodeDevice(new string('c', 64), DateTimeOffset.UtcNow.AddMinutes(1), "pending", "Office", "windows", "123456");
        using var peer = new Peer(new { devices = new[] { device } }, HttpStatusCode.Forbidden);
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.Equal(device, Assert.Single((await vm.DevicesAsync(default))!));
        Assert.Empty(peer.Writes);
        Assert.Null(await vm.DevicesAsync(default, device));
        Assert.Equal("/code/devices/approve", Assert.Single(peer.WritePaths));
        Assert.Contains("Reopen Paired devices", vm.Notice, StringComparison.Ordinal);
        Assert.False(vm.NeedsDeviceSignIn);
        Assert.True(vm.CanPair);
        peer.ApiBaseUrl = "https://another.invalid";
        Assert.Null(await vm.DevicesAsync(default, device, remove: true));
        Assert.Single(peer.Writes);
    }

    [Fact]
    public async Task NoRequestsForDisabledCapabilities()
    {
        using var peer = new Peer(Done with { Github = true, Pushed = "a1" });
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync("one", default));
        Assert.False(await vm.LoadRoutinesAsync(default));
        Assert.Null(await vm.HostedChecksAsync(default));
        Assert.Empty(peer.Writes);
    }

    [Fact]
    public async Task AcknowledgedFailedReviewKeepsItsVerdictAndDefersToAnOpenQuestion()
    {
        var task = Done with { Failure = new("f1", "verification", "failed", false), AttentionReason = "failure" };
        var assignment = new CodeAssignment(task.Id, false, null) { AcknowledgedFailureId = "f1" };
        using var peer = new Peer(new CodeProjects([], [assignment], 1)) { Projects = true, Rows = [task] };
        using var http = new HttpClient(peer);
        var model = peer.ViewModel(http);
        Assert.True(await model.RefreshAsync(default));
        var row = Assert.Single(model.Choices(""));
        Assert.Equal("Checks failed", row.TaskStatus);
        Assert.False(row.NeedsAttention);
        Assert.Equal("Question to answer", CodeSessionChoice.Status(task with { Question = new("q", "Confirm?", []) }));
    }

    [Fact]
    public async Task CountsUseOnlyVisibleNewestRowsAndAcknowledgeOneFailure()
    {
        var task = Done with { Id = "blocked", State = "blocked", Title = "Blocked", TargetId = "calendar" };
        var review = Done with { Id = "ready" };
        var pin = new CodeAssignment(task.Id, true, "project");
        var projects = new CodeProjects([new("project", "Work", false)], [pin], 7);
        var archived = projects with { Items = [pin with { ArchivedVersion = task.Version }], Version = 8 };
        var failed = task with { Version = 4, State = "failed", Failure = new("f1", "verification", "incomplete", true, "r"),
            Review = new("r", "+file", false, [], [new("example.md", "A")]) };
        var dismissed = projects with { Items = [pin with { AcknowledgedFailureId = "f1" }], Version = 9 };
        using var peer = new Peer(HttpStatusCode.ServiceUnavailable, projects, task, archived, archived, task,
            projects, projects, failed, dismissed, projects, failed, failed with { State = "running", Version = 5 })
        {
            Rows = [task with { Version = 2 }, Running, review, task],
            Projects = true
        };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        CodeTaskResults Rows(string search = "") => CodeTaskResults.Create(vm.Choices(search));
        void Counts(int all, int attention, int hidden)
        {
            var rows = Rows();
            Assert.Equal(all, rows.Current.Length);
            Assert.Equal(attention, rows.Attention.Length);
            Assert.Single(rows.Active);
            Assert.Single(rows.Review);
            Assert.Equal(hidden, rows.Archived.Length);
        }

        Assert.False(await vm.RefreshAsync(default));
        Assert.Empty(vm.Sessions);
        Assert.True(await vm.RefreshAsync(default));
        Counts(3, 1, 0);
        Assert.True(await vm.OpenAsync(task.Id, default));
        Assert.True(await vm.OrganizeAsync(task, true, default));
        Counts(2, 0, 1);
        Assert.Empty(Rows("Work").Current);
        Assert.Equal(task.Id, Assert.Single(Rows("Work").Archived).Session.Id);
        Assert.True(await vm.RefreshAsync(default));
        Counts(2, 0, 1);
        Assert.True(await vm.OrganizeAsync(vm.Detail!, true, default));
        Counts(3, 1, 0);
        peer.Rows = [failed, Running, review];
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OrganizeAsync(vm.Detail!, false, default));
        Counts(3, 0, 0);
        Assert.Equal("failed", vm.Detail!.State);
        Assert.True(await vm.RefreshAsync(default));
        Counts(3, 1, 0);
        Assert.True(await vm.RetryCheckAsync(vm.Detail!, default));
        Assert.Contains("failureId", peer.Writes.Last());
        Assert.DoesNotContain("prompt", peer.Writes.Last());
    }

    private static CodeSession IncompleteCheck => Done with
    {
        TargetId = "calendar",
        State = "failed",
        Failure = new("f1", "verification", "incomplete", true, "r"),
        Review = new("r", "+file", false, [], [new("example.md", "A")])
    };

    [Theory]
    [InlineData("transport")]
    [InlineData("timeout")]
    [InlineData("server")]
    [InlineData("invalid")]
    [InlineData("stale")]
    public async Task UnconfirmedCheckPausesChangesUntilRefreshAndReusesOnlyTheSameRequest(string failure)
    {
        var task = IncompleteCheck;
        var projects = new CodeProjects([], [], 1);
        object response = failure switch
        {
            "transport" => new HttpRequestException(),
            "timeout" => new TaskCanceledException(),
            "server" => HttpStatusCode.BadGateway,
            "invalid" => "bad response",
            _ => task
        };
        using var peer = new Peer(projects, task, response, HttpStatusCode.ServiceUnavailable,
            projects, task with { Version = 2 }, projects, task, Done with { Version = 4 })
        {
            Projects = true,
            Rows = [task],
            Routines = true
        };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync(task.Id, default));
        Assert.False(await vm.RetryCheckAsync(vm.Detail!, default));
        Assert.Contains("Refresh tasks", vm.Notice);
        Assert.True(vm.CanCompose);
        Assert.False(vm.CanSend);
        Assert.False(vm.CanRetryCheck);
        Assert.False(vm.CanLoadRoutines);
        Assert.False(await vm.RetryCheckAsync(vm.Detail!, default));
        Assert.False(await vm.SendAsync(null, "Keep my draft", default));
        Assert.False(await vm.OrganizeAsync(vm.Detail!, true, default));
        Assert.False(await vm.OrganizeAsync(vm.Detail!, false, default));
        vm.NewSession();
        Assert.Equal(task.Id, vm.Detail?.Id);
        Assert.False(await vm.RefreshAsync(default));
        Assert.False(await vm.RefreshAsync(default));
        Assert.Contains("Refresh tasks", vm.Notice);
        Assert.False(vm.CanChangeTask);
        Assert.True(await vm.RefreshAsync(default));
        Assert.Null(vm.Notice);
        Assert.True(vm.CanSend);
        Assert.True(vm.CanRetryCheck);
        Assert.Single(peer.Writes);
        Assert.True(await vm.RetryCheckAsync(vm.Detail!, default));
        Assert.Equal(2, peer.Writes.Count);
        Assert.Equal(peer.Writes[0], peer.Writes[1]);
        Assert.False(vm.CanRetryCheck);
        Assert.Empty(vm.Detail!.FailureSummary());
    }

    [Fact]
    public async Task RefreshAfterLostCheckFindsTheCompletedTaskWithoutReplayingIt()
    {
        var task = IncompleteCheck;
        var projects = new CodeProjects([], [], 1);
        var completed = Done with { Version = task.Version + 1 };
        using var peer = new Peer(projects, task, new HttpRequestException(), projects, completed)
        {
            Projects = true,
            Rows = [task]
        };
        using var http = new HttpClient(peer);
        var vm = peer.ViewModel(http);
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(await vm.OpenAsync(task.Id, default));
        Assert.False(await vm.RetryCheckAsync(vm.Detail!, default));
        peer.Rows = [completed];
        Assert.True(await vm.RefreshAsync(default));
        Assert.True(vm.CanChangeTask);
        Assert.False(vm.CanRetryCheck);
        Assert.Empty(vm.Detail!.FailureSummary());
        Assert.Single(peer.Writes);
    }

    private sealed class Peer(params object[] responses) : HttpMessageHandler, IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        private readonly Queue<object> replies = new(responses);

        public HttpStatusCode? Failure { get; set; }
        public bool Local { get; init; }
        public bool Projects { get; init; }
        public CodeSession[] Rows { get; set; } = [Running];

        public bool CanCreate { get; init; } = true;

        public bool CustomBranches { get; init; }

        public string[]? Actions { get; init; }

        public bool Routines { get; init; }

        public bool Optional { get; init; }

        public bool TurnModels { get; init; }

        public string[]? Models { get; init; } = ["alternate", "default"];

        public Dictionary<string, string[]>? Efforts { get; set; }

        public List<string> Writes { get; } = [];

        public List<string> WritePaths { get; } = [];

        public string ApiBaseUrl { get; set; } = "https://test.invalid";

        public string? GetAccessToken() => "test";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public CodePageViewModel ViewModel(HttpClient http) => new(new CodeSessionsClient(http, this, this, this), this, this);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content != null)
            {
                WritePaths.Add(request.RequestUri!.AbsolutePath);
                Writes.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            }

            object reply = request.RequestUri!.AbsolutePath switch
            {
                "/code/capabilities" when Failure.HasValue => Failure.Value,
                "/code/capabilities" => new CodeCapabilities(true, 1, CanCreate, true,
                    [new CodeTarget("calendar", "Calendar", "develop", "Local", Local: Local)],
                    Actions ?? (Local ? ["rerun", "commit"] : ["rerun"]), CanPair: true, WorktreeStatus: Local,
                    Model: "default", Models: Models, TurnModels: TurnModels, Routines: Routines, Ci: Routines)
                    { ReasoningEfforts = Efforts, CustomBranches = CustomBranches, RepositoryOptional = Optional,
                        Projects = Projects, Archive = Projects, FailureRecovery = Projects },
                "/code/sessions" when request.Method == HttpMethod.Get => new CodeSessionList(Rows),
                _ => replies.Dequeue()
            };
            if (reply is Exception error) throw error;
            return new HttpResponseMessage(reply is HttpStatusCode status ? status : HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(reply, GaiaJson.Options))
            };
        }
    }
}
