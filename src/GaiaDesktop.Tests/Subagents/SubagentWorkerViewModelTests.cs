using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Factories.Interfaces;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Subagents;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Subagents;

namespace GaiaDesktop.Tests.Subagents;

public sealed class SubagentWorkerViewModelTests
{
    [Fact]
    public async Task ReportProgressRemainsAfterItsCanonicalToolAndBeforeTheAnswerAcrossRefreshes()
    {
        var service = new FakeService();
        service.Worker.Reports = [new() { Id = "report", SubagentId = service.Worker.Id, ParentRunId = "parent", ChildRunId = "run", Message = "Progress" }];
        var tool = new MessageContentItem { Type = "tool_invocation", FunctionName = "subagent_report", Status = "completed", DisplayResult = System.Text.Json.JsonSerializer.SerializeToElement(new { value = new { id = "report", subagentId = service.Worker.Id, parentRunId = "parent", childRunId = "run" } }) };
        var message = new ChatMessage { Id = "answer", ConversationId = service.Worker.ConversationId, RunId = "run", Role = "assistant", Content = [tool, new() { Type = "text", Text = "Answer" }] };
        service.Detail = () => Task.FromResult(new SubagentDetail(service.Worker, [new() { Id = "run", ConversationId = service.Worker.ConversationId, ParentRunId = "parent" }], [message], null));
        using var vm = Create(service);
        await vm.RefreshCommand.ExecuteAsync(null);
        var row = Assert.Single(vm.Messages);
        Assert.Equal("subagent_report", row.Content[0].FunctionName);
        Assert.Equal("Progress", row.Content[1].Text);
        Assert.Equal("Answer", row.Content[2].Text);
        Assert.Equal(2, message.Content.Count);
        Assert.Empty(vm.UnlinkedReports);
        vm.FollowUpText = "Unsent draft";
        vm.SelectAssignment("run");
        Assert.False(vm.IsAllActivity);
        Assert.Equal("Unsent draft", vm.FollowUpText);
        vm.SelectAssignment(null);
        Assert.True(vm.IsAllActivity);
        Assert.Equal("Unsent draft", vm.FollowUpText);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Same(row, Assert.Single(vm.Messages));
        Assert.Equal(3, row.Content.Count);
        service.Worker.Reports.Add(new() { Id = "unlinked", SubagentId = service.Worker.Id, ParentRunId = "parent", ChildRunId = "run", Message = "Saved report" });
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("unlinked", Assert.Single(vm.UnlinkedReports).Id);
        vm.SelectAssignment("missing");
        Assert.Empty(vm.UnlinkedReports);
        vm.SelectAssignment(null);
        service.Worker.Reports[0].ParentRunId = "foreign";
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(2, row.Content.Count);
        Assert.Equal("unlinked", Assert.Single(vm.UnlinkedReports).Id);
    }

    [Fact]
    public async Task ConversationOverviewCanCloseAnIdleRetainedWorkerWithoutAnActiveParent()
    {
        var service = new FakeService();
        using var vm = Create(service);
        vm.SetActiveParent(null);
        Assert.True(vm.CloseCommand.CanExecute(null));
        await vm.CloseCommand.ExecuteAsync(null);
        Assert.Equal("worker", service.ClosedWorkerId);
        Assert.Equal("Closed", vm.StatusLabel);
    }

    [Fact]
    public async Task MessageFocusKeepsAllAssignmentsButCurrentApprovalAndActionsFenced()
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "new-run";
        service.Worker.CurrentRunStatus = "running";
        service.Worker.CurrentRunStatusDetail = "waiting_for_approval";
        service.Worker.Reports = [new() { Id = "old-report", SubagentId = "worker", ParentRunId = "old-parent" },
            new() { Id = "new-report", SubagentId = "worker", ParentRunId = "new-parent" }];
        List<ChatMessage> messages = [new() { Id = "old-task", ConversationId = "child-chat", Role = "user", Content = [new() { Type = "text", Text = "Earlier instruction" }] },
            new() { Id = "old-answer", ConversationId = "child-chat", Role = "assistant", Content = [new() { Type = "text", Text = "Earlier result" }] },
            new() { Id = "new-task", ConversationId = "child-chat", Role = "user", Content = [new() { Type = "text", Text = "Current instruction" }] }];
        var recovery = new RunRecoveryResponseDto { RunId = "new-run", ConversationId = "child-chat", Status = "running", StatusDetail = "waiting_for_approval",
            PendingApproval = new() { ApprovalRequestId = "new-approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } };
        service.Detail = () => Task.FromResult(new SubagentDetail(service.Worker,
            [new() { Id = "old-run", ConversationId = "child-chat", ParentRunId = "old-parent", Status = "completed", TriggerMessageId = "old-task", ResultMessageId = "old-answer" },
                new() { Id = "new-run", ConversationId = "child-chat", ParentRunId = "new-parent", Status = "running", TriggerMessageId = "new-task" }], messages, recovery));
        using var vm = Create(service);
        vm.SetActiveParent("new-parent");
        vm.SetInspectionParent("old-parent");
        vm.SetParentTasks(new Dictionary<string, SubagentParentTask> { ["old-parent"] = new("Earlier parent question", "completed") });
        vm.FollowUpText = "Preserved draft";
        await vm.RefreshAsync(false);
        Assert.Equal(2, vm.Runs.Count);
        var assignment = vm.Runs[0];
        Assert.True(assignment.IsFocused);
        Assert.False(vm.Runs[1].IsFocused);
        Assert.Equal("2 assignments shown", vm.AssignmentHistoryNotice);
        Assert.Equal("Earlier instruction", assignment.Assignment);
        Assert.Equal("Earlier result", assignment.Result);
        Assert.Equal("Earlier parent question", assignment.ParentTitle);
        Assert.Equal("Completed", vm.TaskStatusLabel);
        Assert.Equal(["old-task", "old-answer", "new-task"], vm.Messages.Select(message => message.Id));
        Assert.Equal("old-report", Assert.Single(vm.Reports).Id);
        Assert.False(vm.CanFollowUp);
        Assert.False(vm.StopCommand.CanExecute(null));
        Assert.False(vm.CloseCommand.CanExecute(null));
        Assert.Equal("Preserved draft", vm.FollowUpText);
        Assert.Contains("read-only", vm.ReadOnlyNotice);
    }

    [Theory]
    [InlineData(null, "Ready")]
    [InlineData("running", "Ready")]
    [InlineData("completed", "Completed")]
    [InlineData("cancelled", "Stopped")]
    [InlineData("failed", "Needs attention")]
    public void RetainedAvailabilityIsIndependentOfTheLatestUpdateAndPreservesDrafts(string? latestStatus, string expected)
    {
        var service = new FakeService();
        service.Worker.LatestRunId = latestStatus == null ? null : "previous";
        service.Worker.LatestRunStatus = latestStatus;
        service.Worker.LatestUpdate = "A detailed result with its own wording.";
        using var vm = Create(service);
        vm.FollowUpText = "Keep this draft";
        Assert.Equal(expected, vm.StatusLabel);
        Assert.Contains("available for another assignment", vm.RetentionNotice);
        Assert.Equal(service.Worker.LatestUpdate, vm.LatestVisibleUpdate);
        vm.Update(new() { Id = service.Worker.Id, State = "open", Revision = 2,
            CurrentRunId = "next", CurrentRunStatus = "running", LatestRunId = "previous", LatestRunStatus = latestStatus });
        Assert.Equal("Working", vm.StatusLabel);
        Assert.Contains("after the current assignment", vm.RetentionNotice);
        Assert.Equal("Keep this draft", vm.FollowUpText);
        Assert.True(vm.CanFollowUp);
    }

    [Fact]
    public void NamedWorkerKeepsIdentitySeparateFromCurrentTaskAndActivityAcrossReuse()
    {
        var service = new FakeService();
        service.Worker.Name = "Authentication reviewer 🔎";
        service.Worker.Assignment = "Review authentication. Preserve all of the original detailed context.";
        service.Worker.Task = "Check token renewal. Include retry behavior.";
        service.Worker.LatestUpdate = "Renewal works; checking retries.";
        using var vm = Create(service);
        var notifications = new List<string?>();
        vm.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
        Assert.Equal("Authentication reviewer 🔎", vm.DisplayName);
        Assert.Equal("Check token renewal.", vm.CurrentTaskSummary);
        Assert.Equal(service.Worker.Task, vm.CurrentTask);
        Assert.True(vm.HasCurrentTaskSummary);
        Assert.Equal("Renewal works; checking retries.", vm.LatestVisibleUpdate);
        Assert.Contains("Authentication reviewer 🔎. Task: Check token renewal.", vm.AccessibilityLabel);

        vm.Update(new() { Id = service.Worker.Id, Name = service.Worker.Name, State = "open", Revision = 1,
            Task = "Check session restoration.", LatestUpdate = "Restoration verified." });
        Assert.Equal("Authentication reviewer 🔎", vm.DisplayName);
        Assert.Equal("Check session restoration.", vm.CurrentTaskSummary);
        Assert.Equal(service.Worker.Assignment, vm.FullAssignment);
        Assert.Equal("Restoration verified.", vm.LatestVisibleUpdate);
        Assert.Contains(nameof(vm.CurrentTaskSummary), notifications);
        Assert.Contains(nameof(vm.AccessibilityLabel), notifications);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void LegacyWorkerUsesTaskTitleWithoutDuplicatingItsSubtitle(string? name)
    {
        var service = new FakeService();
        service.Worker.Name = name;
        service.Worker.Task = "Inspect token renewal. Preserve full context.";
        using var vm = Create(service);
        Assert.Equal("Inspect token renewal.", vm.DisplayName);
        Assert.False(vm.HasCurrentTaskSummary);
        Assert.DoesNotContain("Task:", vm.AccessibilityLabel, StringComparison.Ordinal);
        Assert.Equal(service.Worker.Task, vm.FullAssignment);
    }

    [Fact]
    public void LongNameRemainsCompleteAndMissingOverviewNameDoesNotEraseKnownIdentity()
    {
        var service = new FakeService();
        var name = "Authentication and session restoration reviewer " + new string('x', 32);
        service.Worker.Name = name;
        service.Worker.Task = "Check retries.";
        using var vm = Create(service);
        Assert.Equal(80, name.Length);
        Assert.Equal(name, vm.DisplayName);
        Assert.Contains(name, vm.AccessibilityLabel);
        vm.Update(new() { Id = service.Worker.Id, State = "open", Revision = 1, Task = "Check retries." });
        Assert.Equal(name, vm.DisplayName);
        Assert.True(vm.HasCurrentTaskSummary);
    }

    [Fact]
    public void NameMatchingCurrentTaskDoesNotRepeatTheSameText()
    {
        var service = new FakeService();
        service.Worker.Name = "Check retries";
        service.Worker.Task = "Check retries";
        using var vm = Create(service);
        Assert.Equal("Check retries", vm.DisplayName);
        Assert.False(vm.HasCurrentTaskSummary);
    }

    [Theory]
    [InlineData("queued", null)]
    [InlineData("running", "queued_subagent")]
    public void UnclaimedAdmissionIsQueuedBeforeItHasACurrentRun(string status, string? detail)
    {
        var service = new FakeService();
        service.Worker.LatestRunId = "unclaimed";
        service.Worker.LatestRunStatus = status;
        service.Worker.LatestRunStatusDetail = detail;
        using var vm = Create(service);
        Assert.Equal("Queued", vm.StatusLabel);
        Assert.Equal("Waiting for a worker slot", vm.LatestVisibleUpdate);
    }

    [Fact]
    public void ReportsRemainChronologicalWhenAReusedWorkersNewRunRestartsItsSequence()
    {
        var service = new FakeService();
        var earlier = DateTimeOffset.Parse("2026-10-21T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        service.Worker.Reports = [
            new() { Id = "new", SubagentId = "worker", ChildRunId = "second", Sequence = 1, CreatedAt = earlier.AddMinutes(1) },
            new() { Id = "old", SubagentId = "worker", ChildRunId = "first", Sequence = 2, CreatedAt = earlier },
            new() { Id = "foreign", SubagentId = "other", ChildRunId = "first", Sequence = 1, CreatedAt = earlier },
            new() { Id = "new", SubagentId = "worker", ChildRunId = "second", Sequence = 1, CreatedAt = earlier.AddMinutes(1) }];
        using var vm = Create(service);
        Assert.Equal(["old", "new"], vm.Reports.Select(report => report.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UncertainRetryWorksWithoutAnActiveParentAndPreservesTheOriginalWireBody(bool legacy)
    {
        var bodies = new List<string>();
        var keys = new List<string>();
        var service = RealService(async request =>
        {
            if (request.Method != HttpMethod.Post) throw new HttpRequestException("Refresh offline");
            bodies.Add(await request.Content!.ReadAsStringAsync());
            keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            return bodies.Count == 1 ? throw new HttpRequestException("Response lost") : JsonRun();
        });
        await Assert.ThrowsAsync<HttpRequestException>(() => legacy
            ? service.FollowUpAsync("worker", "Continue", "original")
            : service.FollowUpForParentAsync("worker", "Continue", "original", "original-parent"));
        using var vm = new SubagentWorkerViewModel(new FakeService().Worker, service, new Factory(), new Dispatcher(), new Clipboard());
        vm.SetActiveParent(null);
        Assert.True(vm.CanFollowUp);
        Assert.Contains("Retry", vm.ReadOnlyNotice);
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Equal(bodies[0], bodies[1]);
        Assert.Equal(keys[0], keys[1]);
        Assert.Null(service.GetPendingFollowUp("worker"));
        vm.FollowUpText = "New instruction";
        Assert.False(vm.CanFollowUp);
    }

    [Theory]
    [InlineData("parent_run_closed")]
    [InlineData("subagent_parent_closed")]
    public async Task DefinitivelyClosedParentRetiresPendingInstructionBeforeNextParent(string code)
    {
        var keys = new List<string>();
        var service = RealService(request =>
        {
            if (request.Method != HttpMethod.Post) throw new HttpRequestException("Refresh offline");
            keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            return Task.FromResult(keys.Count == 1 ? new HttpResponseMessage(System.Net.HttpStatusCode.Conflict)
                { Content = new StringContent($"{{\"message\":\"Parent completed\",\"code\":\"{code}\",\"retryable\":false}}") } : JsonRun());
        });
        using var vm = new SubagentWorkerViewModel(new FakeService().Worker, service, new Factory(), new Dispatcher(), new Clipboard());
        vm.SetActiveParent("old-parent");
        vm.FollowUpText = "Continue";
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Null(service.GetPendingFollowUp("worker"));
        vm.SetActiveParent("next-parent");
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Equal(2, keys.Count);
        Assert.NotEqual(keys[0], keys[1]);
    }

    [Theory]
    [InlineData("intermediate_text", "subagent_update_parent_1", true)]
    [InlineData("intermediate_text", "diagnostic_1", false)]
    [InlineData("reasoning_text", "subagent_update_parent_1", false)]
    public void ExplicitParentProgressIdentityDoesNotEnableHiddenReasoning(string type, string id, bool expected)
    {
        Assert.Equal(expected, new MessageContentItem { Type = type, ContentItemId = id }.IsSubagentProgressUpdate);
    }

    [Fact]
    public void RetainedWorkerIsReadyWithoutActiveParentAndKeepsReportsSeparateFromTranscript()
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = null;
        service.Worker.LatestRunStatus = "running";
        service.Worker.LatestRunStatusDetail = "waiting_for_approval";
        service.Worker.Reports = [new() { Id = "report", SubagentId = service.Worker.Id, ChildRunId = "turn", ParentRunId = "later", Sequence = 1, Message = "Checked first source" }];
        using var vm = Create(service);
        vm.SetActiveParent(null);
        vm.FollowUpText = "Continue";
        Assert.False(vm.CanFollowUp);
        Assert.Equal("Ready", vm.StatusLabel);
        Assert.Contains("Retained", vm.ReadOnlyNotice);
        Assert.Equal("Checked first source", Assert.Single(vm.Reports).Message);
        Assert.Empty(vm.Messages);
        vm.SetActiveParent("later");
        Assert.True(vm.CanFollowUp);
        service.Worker.Reports = null;
        vm.Update(service.Worker);
        Assert.Single(vm.Reports);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(413)]
    [InlineData(422)]
    public async Task DefinitiveSdkRejectionAllowsCorrectedDraftWithANewIdentity(int status)
    {
        var keys = new List<string>();
        var service = RealService(request =>
        {
            if (request.Method != HttpMethod.Post) throw new HttpRequestException("Refresh offline");
            keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            return Task.FromResult(keys.Count == 1 ? new HttpResponseMessage((System.Net.HttpStatusCode)status)
                { Content = new StringContent("{\"message\":\"Instruction rejected\",\"code\":\"invalid_input\"}") } : JsonRun());
        });
        using var vm = new SubagentWorkerViewModel(new FakeService().Worker, service, new Factory(), new Dispatcher(), new Clipboard());
        vm.SetActiveParent("parent");
        vm.FollowUpText = "Invalid instruction";
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Contains("Instruction rejected", vm.Error);
        Assert.Null(service.GetPendingFollowUp("worker"));
        vm.FollowUpText = "Corrected instruction";
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Equal(2, keys.Count);
        Assert.NotEqual(keys[0], keys[1]);
        Assert.Null(service.GetPendingFollowUp("worker"));
    }

    [Theory]
    [InlineData(408)]
    [InlineData(409)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task UncertainSdkResponseKeepsPendingIdentityAndBlocksDifferentDraft(int status)
    {
        var keys = new List<string>();
        var service = RealService(request =>
        {
            if (request.Method != HttpMethod.Post) throw new HttpRequestException("Refresh offline");
            keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            return Task.FromResult(keys.Count == 1 ? new HttpResponseMessage((System.Net.HttpStatusCode)status)
                { Content = new StringContent("{\"message\":\"Try later\"}") } : JsonRun());
        });
        using var vm = new SubagentWorkerViewModel(new FakeService().Worker, service, new Factory(), new Dispatcher(), new Clipboard());
        vm.SetActiveParent("parent");
        vm.FollowUpText = "Original instruction";
        await vm.FollowUpCommand.ExecuteAsync(null);
        var pending = service.GetPendingFollowUp("worker");
        Assert.NotNull(pending);
        vm.FollowUpText = "Different instruction";
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Single(keys);
        Assert.Equal(pending, service.GetPendingFollowUp("worker"));
        vm.FollowUpText = "Original instruction";
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Equal(keys[0], keys[1]);
        Assert.Null(service.GetPendingFollowUp("worker"));
    }

    [Fact]
    public async Task CanonicalAssignmentIsRetainedForQueuedClosedWorkersWithoutHistory()
    {
        var service = new FakeService();
        var full = new string('x', 1200);
        service.Worker.Assignment = full;
        service.Worker.Task = "Bounded preview";
        using var vm = Create(service);
        Assert.Equal(full, vm.FullAssignment);
        await vm.RefreshAsync();
        service.Detail = () => Task.FromException<SubagentDetail>(new HttpRequestException("Detail offline after acknowledgement"));
        await vm.CloseCommand.ExecuteAsync(null);
        Assert.False(vm.CanAcceptInstructions);
        Assert.False(vm.CloseCommand.CanExecute(null));
        Assert.Equal(full, vm.FullAssignment);
        vm.Update(new() { Id = "worker", ParentRunId = "parent-run", ConversationId = "child-chat", State = "closed", Revision = 3, Task = "Preview" });
        Assert.Equal(full, vm.FullAssignment);
        Assert.Empty(vm.Messages);
        Assert.Empty(vm.Runs);
    }

    [Fact]
    public async Task LostFollowUpReusesItsKeyAfterNavigationDisposesAndRecreatesTheWorker()
    {
        var keys = new List<string>();
        var service = RealService(request =>
        {
            if (request.Method != HttpMethod.Post) throw new HttpRequestException("Detail temporarily offline");
            keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            return keys.Count == 1 ? Task.FromException<HttpResponseMessage>(new HttpRequestException("Response lost"))
                : Task.FromResult(JsonRun());
        });
        var worker = new FakeService().Worker;
        var first = new SubagentWorkerViewModel(worker, service, new Factory(), new Dispatcher(), new Clipboard());
        first.SetActiveParent("parent");
        first.FollowUpText = "Retained instruction";
        await first.FollowUpCommand.ExecuteAsync(null);
        Assert.NotNull(service.GetPendingFollowUp(worker.Id));
        first.Dispose(); // Same transition as ChatPageViewModel.StopSubagentRecovery.
        using var reopened = new SubagentWorkerViewModel(worker, service, new Factory(), new Dispatcher(), new Clipboard());
        reopened.SetActiveParent("parent");
        Assert.Equal("Retained instruction", reopened.FollowUpText);
        await reopened.FollowUpCommand.ExecuteAsync(null);
        Assert.Equal(2, keys.Count);
        Assert.Equal(keys[0], keys[1]);
        Assert.Null(service.GetPendingFollowUp(worker.Id));
    }

    [Fact]
    public async Task LateAcknowledgementCannotEraseANewerPendingOperation()
    {
        var oldResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var service = RealService(_ => ++calls switch
        {
            1 => oldResponse.Task,
            2 => Task.FromResult(JsonRun()),
            _ => Task.FromException<HttpResponseMessage>(new HttpRequestException("Response lost"))
        });
        var old = service.FollowUpAsync("worker", "First", "first-key");
        await service.FollowUpAsync("worker", "First", "retry-key");
        await Assert.ThrowsAsync<HttpRequestException>(() => service.FollowUpAsync("worker", "Newer", "new-key"));
        oldResponse.SetResult(JsonRun());
        await old;
        Assert.Equal("new-key", service.GetPendingFollowUp("worker")!.Key);
    }

    private static GaiaDesktop.Services.Subagents.SubagentsService RealService(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback)
    {
        var http = new HttpClient(new OperationHandler(callback));
        var endpoint = new OperationEndpoint(); var token = new OperationToken(); var refresh = new OperationRefresh();
        return new(new Gaia.Sdk.Subagents.SubagentsClient(http, endpoint, token, refresh), new Gaia.Sdk.Runs.RunsClient(http, endpoint, token, refresh),
            new Gaia.Sdk.Conversations.ConversationsClient(http, endpoint, token, refresh), token, endpoint);
    }
    private static HttpResponseMessage JsonRun() => new(System.Net.HttpStatusCode.OK)
    { Content = new StringContent("{\"id\":\"child-next\",\"conversationId\":\"child-chat\",\"status\":\"queued\"}") };
    private sealed class OperationHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => callback(request);
    }
    private sealed class OperationEndpoint : Gaia.Sdk.Core.IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test"; }
    private sealed class OperationToken : Gaia.Sdk.Core.IGaiaTokenProvider { public string? GetAccessToken() => "test-token"; }
    private sealed class OperationRefresh : Gaia.Sdk.Core.IGaiaAuthRefreshHandler
    { public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("test-token"); }

    [Fact]
    public void Presentation_CompactsTheTitleWithoutLosingAssignmentOrClosedWorkerDraft()
    {
        var service = new FakeService();
        var assignment = "Review the native subagent layout.\nPreserve the full assignment, context and every historical turn.";
        service.Worker.Task = assignment;
        service.Worker.CurrentRunId = "run";
        using var vm = Create(service);
        Assert.Equal("Review the native subagent layout.", vm.TaskTitle);
        Assert.Equal(assignment, vm.FullAssignment);
        Assert.True(vm.HasCurrentWork);
        Assert.Equal("Latest activity", vm.LatestUpdateHeading);
        vm.FollowUpText = "Keep this unsent instruction";
        vm.Update(new() { Id = "worker", ParentRunId = "parent-run", RootRunId = "parent-run", ConversationId = "child-chat",
            State = "closed", Revision = 2, Task = assignment });
        Assert.False(vm.HasCurrentWork);
        Assert.False(vm.CanAcceptInstructions);
        Assert.Equal("Latest activity", vm.LatestUpdateHeading);
        Assert.Contains("history remain available", vm.ReadOnlyNotice);
        Assert.Equal("Keep this unsent instruction", vm.RetainedInstruction);
        Assert.Equal(assignment, vm.FullAssignment);
    }

    [Fact]
    public async Task FullAssignment_PrefersAllOriginalTextBlocksOverBoundedOverviewAndLaterFollowUp()
    {
        var service = new FakeService();
        service.Worker.Task = "Overview preview";
        service.Transcript = [
            new() { Id = "original", Role = "user", ConversationId = "child-chat", Content = [new() { Type = "text", Text = "Original assignment." }, new() { Type = "text", Text = new string('x', 1100) }] },
            new() { Id = "follow-up", Role = "user", ConversationId = "child-chat", Content = [new() { Type = "text", Text = "Later follow-up" }] }
        ];
        using var vm = Create(service);
        Assert.Equal("Overview preview", vm.FullAssignment);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Original assignment.\n\n" + new string('x', 1100), vm.FullAssignment);
        Assert.Equal("Original assignment.", vm.TaskTitle);
    }
    [Theory]
    [InlineData("Verified **5,800** in `report.json`; [details](https://example.test/report).", "Verified 5,800 in report.json; details.")]
    [InlineData("Quantity 3*4; file_name and __verified__.", "Quantity 3*4; file_name and verified.")]
    [InlineData("[first](url) [second](url) ![third](img)", "first second third")]
    [InlineData("See ``a`` and `c`", "See a and c")]
    public void LatestPreview_StripsPairedInlineMarkersAndKeepsLiteralPunctuation(string input, string expected)
    {
        var service = new FakeService();
        service.Worker.LatestUpdate = input;
        using var vm = Create(service);
        Assert.Equal(expected, vm.LatestVisibleUpdate);
        Assert.Equal(input, service.Worker.LatestUpdate);
    }
    [Fact]
    public void ActivityLauncher_TracksCanonicalActiveCount()
    {
        var first = new FakeService();
        first.Worker.CurrentRunId = "run";
        first.Worker.CurrentRunStatus = "running";
        using var worker = Create(first);
        var activity = new SubagentActivityMessageViewModel("parent");
        activity.Workers.Add(worker);
        Assert.Equal("Subagents · 1 active", activity.Heading);
        worker.Update(new() { Id = "worker", ParentRunId = "parent-run", RootRunId = "parent-run", ConversationId = "child-chat", State = "closed", Revision = 2 });
        Assert.Equal("Subagents · 1 shown", activity.Heading);
        var second = new FakeService();
        second.Worker.Id = "second-worker";
        second.Worker.State = "closed";
        using var closedWorker = Create(second);
        activity.Workers.Add(closedWorker);
        Assert.Equal("Subagents · 2 shown", activity.Heading);
        activity.Workers.Clear();
        Assert.Equal("Subagents · 0 shown", activity.Heading);
    }

    [Theory]
    [InlineData("open", "queued", null)]
    [InlineData("open", "running", "waiting_for_subagents")]
    [InlineData("open", "running", "waiting_for_approval")]
    [InlineData("open", "running", "cancel_requested")]
    [InlineData("closing", "running", null)]
    public void ActivityLauncher_CountsQueuedWaitingApprovalAndStoppingWork(string state, string status, string? detail)
    {
        var service = new FakeService();
        service.Worker.State = state;
        service.Worker.CurrentRunId = "run";
        service.Worker.CurrentRunStatus = status;
        service.Worker.CurrentRunStatusDetail = detail;
        using var worker = Create(service);
        var activity = new SubagentActivityMessageViewModel("parent");
        activity.Workers.Add(worker);
        Assert.Equal("Subagents · 1 active", activity.Heading);
    }

    [Fact]
    public void Overview_RejectsOlderRunActivityWithinTheSameResourceRevision()
    {
        var service = new FakeService();
        service.Worker.LastActivityAt = DateTimeOffset.UtcNow;
        service.Worker.LatestUpdate = "New progress";
        using var vm = Create(service);
        vm.Update(new() { Id = "worker", ParentRunId = "parent-run", RootRunId = "parent-run", ConversationId = "child-chat", State = "open",
            Revision = service.Worker.Revision, LastActivityAt = service.Worker.LastActivityAt.Value.AddSeconds(-1), LatestUpdate = "Old progress" });
        Assert.Equal("New progress", vm.LatestVisibleUpdate);
    }

    [Theory]
    [InlineData("open", "running", "waiting_for_approval", "Needs approval")]
    [InlineData("open", "running", "queued_subagent", "Queued")]
    [InlineData("open", "running", "streaming", "Working")]
    [InlineData("open", "running", "waiting_for_subagents", "Waiting")]
    [InlineData("open", "running", "waiting_for_budget", "Paused for budget")]
    [InlineData("open", "running", "waiting_for_recovery", "Paused for recovery")]
    [InlineData("open", "queued", "waiting_for_approval", "Queued")]
    [InlineData("open", "completed", "queued_subagent", "Completed")]
    [InlineData("open", "completed", "waiting_for_approval", "Completed")]
    [InlineData("open", "cancelled", "waiting_for_approval", "Stopped")]
    [InlineData("open", "failed", null, "Needs attention")]
    [InlineData("closing", "running", null, "Closing")]
    [InlineData("closed", "completed", null, "Closed")]
    public void Overview_UsesCanonicalStatusAndReadableTask(string state, string status, string? detail, string expected)
    {
        var service = new FakeService();
        service.Worker.State = state;
        service.Worker.Task = "  Check   the calculation  ";
        service.Worker.Model = "azure/gpt-6.1-sol";
        service.Worker.LatestUpdate = "Intermediate assistant progress";
        service.Worker.CurrentRunId = status is "completed" or "failed" ? null : "run";
        service.Worker.CurrentRunStatus = status;
        service.Worker.CurrentRunStatusDetail = detail;
        service.Worker.LatestRunStatus = status;
        service.Worker.LatestRunStatusDetail = detail;
        using var vm = Create(service);
        Assert.Equal(expected, vm.StatusLabel);
        Assert.Equal(expected, vm.TaskStatusLabel);
        Assert.Equal(expected == "Working", vm.IsWorking);
        Assert.Equal("Check the calculation", vm.TaskTitle);
        Assert.Equal("Azure · gpt-6.1-sol", vm.ProviderModelLabel);
        Assert.Equal("Intermediate assistant progress", vm.LatestVisibleUpdate);
    }

    [Fact]
    public async Task FollowUp_RetainsItsKeyAfterAnUncertainResponse()
    {
        var service = new FakeService { FailFollowUpOnce = true };
        using var vm = Create(service);
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.FollowUpText = "Continue investigating";
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Equal("Response lost", vm.Error);
        Assert.Equal("Continue investigating", vm.FollowUpText);
        await vm.FollowUpCommand.ExecuteAsync(null);
        Assert.Equal(2, service.FollowUps.Count);
        Assert.Equal(service.FollowUps[0], service.FollowUps[1]);
        Assert.Equal("worker", service.FollowUps[0].Id);
        Assert.Equal("Continue investigating", service.FollowUps[0].Text);
        Assert.False(string.IsNullOrWhiteSpace(service.FollowUps[0].Key));
        Assert.Equal("", vm.FollowUpText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Actions_TargetTheActualChildRunAndWorker(bool activeParentDiscoveryAvailable)
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "child-run";
        service.Recovery = new() { RunId = "child-run", ConversationId = "child-chat", LatestSequence = 7, Status = "running", PendingApproval = new() { ApprovalRequestId = "child-approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } };
        using var vm = Create(service);
        if (!activeParentDiscoveryAvailable) vm.SetActiveParent(null);
        await vm.RefreshCommand.ExecuteAsync(null);
        var approval = Assert.Single(vm.Messages.OfType<ToolApprovalMessageViewModel>());
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)approval.ApproveCommand).ExecuteAsync(null);
        Assert.Equal(("child-run", "child-chat", "child-approval", true), service.LastDecision);
        await vm.StopCommand.ExecuteAsync(null);
        await vm.CloseCommand.ExecuteAsync(null);
        Assert.Equal("child-run", service.StoppedRunId);
        Assert.Equal("worker", service.ClosedWorkerId);
        Assert.False(vm.FollowUpCommand.CanExecute(null));
    }

    [Fact]
    public async Task TranscriptApprovalActions_UseTheDedicatedChildCard()
    {
        var tool = new MessageContentItem { Type = "tool_invocation", Status = "requires_approval", PendingApproval = new() { ApprovalRequestId = "request", Status = "pending" } };
        var service = new FakeService { Transcript = [new() { Id = "message", Role = "assistant", ConversationId = "child-chat", Content = [tool] }] };
        Assert.True(tool.HasPendingApprovalPending);
        using var vm = Create(service);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(tool.UsesSeparateApprovalCard);
        Assert.False(tool.HasPendingApprovalPending);
        Assert.Equal("request", tool.PendingApproval?.ApprovalRequestId);
    }

    [Fact]
    public async Task ExpandedWorker_ReattachesFromItsRecoveredCursorAndStopsOnDispose()
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "child-run";
        service.Recovery = new() { RunId = "child-run", ConversationId = "child-chat", Status = "running", LatestSequence = 42 };
        var vm = Create(service);
        vm.IsExpanded = true;
        await vm.RefreshCommand.ExecutionTask!;
        Assert.Equal(("child-run", 42), service.Watched);
        vm.Dispose();
        Assert.True(service.WatchToken.IsCancellationRequested);
    }

    [Theory]
    [InlineData("approved", true)]
    [InlineData("rejected", true)]
    [InlineData("pending", false)]
    public async Task RecoveredApprovalOnlyBlocksReattachmentWhilePending(string approvalStatus, bool shouldWatch)
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "child-run";
        service.Recovery = new() { RunId = "child-run", ConversationId = "child-chat", Status = "running", LatestSequence = 42,
            PendingApproval = new() { ApprovalRequestId = "approval", Status = approvalStatus, GatedToolCalls = [new() { ToolName = "harmless_test" }] } };
        using var vm = Create(service);
        vm.IsExpanded = true;
        await vm.RefreshCommand.ExecutionTask!;
        Assert.Equal(shouldWatch, service.Watched.HasValue);
        if (shouldWatch) Assert.Equal(("child-run", 42), service.Watched);
        Assert.Equal(!shouldWatch, vm.Messages.OfType<ToolApprovalMessageViewModel>().Any());
    }

    [Fact]
    public async Task Refresh_PreservesUnchangedMessageAndMediaInstances()
    {
        var service = new FakeService { Transcript = [new() { Id = "message", Role = "assistant", ConversationId = "child-chat",
            Content = [new() { Type = "audio", MediaId = "audio", Url = "https://media.test/one", UrlExpiresAt = DateTimeOffset.UtcNow.AddHours(1) }] }] };
        using var vm = Create(service);
        await vm.RefreshAsync();
        var message = Assert.Single(vm.Messages);
        var media = Assert.Single(message.Content);
        service.Transcript = [new() { Id = "message", Role = "assistant", ConversationId = "child-chat",
            Content = [new() { Type = "audio", MediaId = "audio", Url = "https://media.test/two", UrlExpiresAt = DateTimeOffset.UtcNow.AddHours(1) }] }];
        await vm.RefreshAsync();
        Assert.Same(message, Assert.Single(vm.Messages));
        Assert.Same(media, Assert.Single(message.Content));
        Assert.Equal("https://media.test/one", media.Url);
    }

    [Fact]
    public async Task Recovery_MergesNewerContentIntoItsExistingSavedMessage()
    {
        var tool = new MessageContentItem { Type = "tool_invocation", ContentItemId = "tool", ToolInvocationId = "invocation", Status = "requires_approval" };
        var service = new FakeService { Transcript = [new() { Id = "message", ConversationId = "child-chat", Role = "assistant", Content = [tool] }] };
        service.Recovery = new() { RunId = "run", ConversationId = "child-chat", LatestSequence = 9,
            PartialMessage = new() { MessageId = "message", ContentItems = [new() { Type = "tool_invocation", ContentItemId = "tool", ToolInvocationId = "invocation", Status = "completed", DisplayResult = System.Text.Json.JsonSerializer.SerializeToElement(new { result = 80 }) }] } };
        using var vm = Create(service);
        await vm.RefreshAsync();
        Assert.Equal("completed", Assert.Single(Assert.Single(vm.Messages).Content).Status);
        Assert.Equal(80, tool.DisplayResult!.Value.GetProperty("result").GetInt32());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Recovery_UsesCanonicalResultIdentityWhenPartialMessageIdIsMissing(string? partialId)
    {
        var media = new MessageContentItem { Type = "image", MediaId = "image", Url = "https://media.test/saved", UrlExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        var service = new FakeService { Transcript = [new() { Id = "canonical-result", ConversationId = "child-chat", Role = "assistant", Content = [new() { Type = "text", Text = "Saved result" }, media] }] };
        service.Recovery = new() { RunId = "run", ConversationId = "child-chat", ResultMessageId = "canonical-result", LatestSequence = 9,
            PartialMessage = new() { MessageId = partialId, ContentItems = [new() { Type = "text", Text = "Recovered result" }, new() { Type = "image", MediaId = "image" }] } };
        using var vm = Create(service);
        await vm.RefreshAsync();
        var message = Assert.Single(vm.Messages);
        Assert.Equal("canonical-result", message.Id);
        Assert.Equal("Recovered result", message.Content[0].Text);
        Assert.Same(media, message.Content[1]);
        await vm.RefreshAsync();
        Assert.Same(message, Assert.Single(vm.Messages));
        Assert.Equal(2, message.Content.Count);
    }

    [Theory]
    [InlineData("running", null, true)]
    [InlineData("queued", "queued_subagent", true)]
    [InlineData("running", "waiting_for_subagents", true)]
    [InlineData("completed", null, false)]
    [InlineData("running", "waiting_for_approval", false)]
    public async Task CleanStreamEndExposesReconnectOnlyForStillActiveCurrentWork(string status, string? detail, bool reconnect)
    {
        var service = new FakeService { CleanWatch = true };
        service.Worker.CurrentRunId = "child-run";
        service.Worker.CurrentRunStatus = status;
        service.Worker.CurrentRunStatusDetail = detail;
        service.Recovery = new() { RunId = "child-run", Status = status, StatusDetail = detail, LatestSequence = 42,
            PendingApproval = detail == "waiting_for_approval" ? new() { ApprovalRequestId = "approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } : null };
        using var vm = Create(service);
        vm.IsExpanded = true;
        await vm.RefreshCommand.ExecutionTask!;
        Assert.Equal(reconnect, vm.HasError);
        if (reconnect) Assert.Contains("Refresh to reconnect", vm.Error);
    }

    [Fact]
    public async Task Refresh_RejectsAnEntireDetailOlderThanTheWorkerProjection()
    {
        var service = new FakeService();
        var pending = new TaskCompletionSource<SubagentDetail>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Detail = () => pending.Task;
        using var vm = Create(service);
        var loading = vm.RefreshAsync();
        vm.Update(new() { Id = "worker", ParentRunId = "parent-run", RootRunId = "parent-run", ConversationId = "child-chat", State = "open", Revision = 2, CurrentRunId = "new-run" });
        pending.SetResult(new(service.Worker, [], [new() { Id = "stale", Role = "assistant", Content = [new() { Type = "text", Text = "stale" }] }],
            new() { RunId = "old-run", Status = "running", PendingApproval = new() { ApprovalRequestId = "stale", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } }));
        await loading;
        Assert.Empty(vm.Messages);
        Assert.Contains("turn active", vm.Label);
    }

    [Fact]
    public async Task MediaAndMessageActions_ArePreparedForSavedAndRecoveredChildContent()
    {
        var saved = new MessageContentItem { Type = "audio", MediaId = "saved" };
        var recovered = new MessageContentItem { Type = "video", MediaId = "recovered" };
        var service = new FakeService { Transcript = [new() { Id = "saved", ConversationId = "child-chat", Role = "assistant", Content = [saved] }],
            Recovery = new() { RunId = "run", ConversationId = "child-chat", PartialMessage = new() { MessageId = "partial", ContentItems = [recovered] } } };
        var configured = new List<ChatMessageViewModel>();
        using var vm = new SubagentWorkerViewModel(service.Worker, service, new Factory(), new Dispatcher(), new Clipboard(),
            content => { foreach (var item in content) item.Url = $"https://media.test/{item.MediaId}"; return Task.CompletedTask; },
            messages => configured.AddRange(messages));
        await vm.RefreshAsync();
        Assert.Equal("https://media.test/saved", saved.Url);
        Assert.Equal("https://media.test/recovered", recovered.Url);
        Assert.Equal(2, configured.Count);
        Assert.All(configured, message => Assert.Equal("child-chat", message.ConversationId));
    }

    [Fact]
    public async Task ApprovalAcknowledgmentSurvivesARefreshFailure()
    {
        var service = new FakeService { FailDetailAfterDecision = true, Recovery = new() { RunId = "child-run", ConversationId = "child-chat", PendingApproval = new() { ApprovalRequestId = "approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } } };
        using var vm = Create(service);
        await vm.RefreshAsync();
        var card = Assert.Single(vm.Messages.OfType<ToolApprovalMessageViewModel>());
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)card.ApproveCommand).ExecuteAsync(null);
        Assert.False(card.IsDecisionInFlight);
        Assert.False(card.IsPending);
        Assert.True(card.NeedsRecovery);
        Assert.False(card.CanSubmitDecision);
        Assert.Equal("approved", card.Approval.Status);
    }

    [Fact]
    public async Task UnconfirmedApprovalRequiresRecoveryBeforeAnExplicitRetry()
    {
        var service = new FakeService { FailDecisionOnce = true, Recovery = new() { RunId = "child-run", ConversationId = "child-chat", PendingApproval = new() { ApprovalRequestId = "approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } } };
        using var vm = Create(service);
        await vm.RefreshAsync();
        var card = Assert.Single(vm.Messages.OfType<ToolApprovalMessageViewModel>());
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)card.ApproveCommand).ExecuteAsync(null);
        Assert.False(card.IsDecisionInFlight);
        Assert.True(card.NeedsRecovery);
        Assert.False(card.CanSubmitDecision);
        await card.RecoverCommand.ExecuteAsync(null);
        Assert.Same(card, Assert.Single(vm.Messages.OfType<ToolApprovalMessageViewModel>()));
        Assert.True(card.CanSubmitDecision);
    }

    [Fact]
    public async Task FollowUpPreservesTextEditedWhileAdmissionIsPending()
    {
        var pending = new TaskCompletionSource<RunDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeService { PendingFollowUp = pending.Task };
        using var vm = Create(service);
        vm.FollowUpText = "First instruction";
        var sending = vm.FollowUpCommand.ExecuteAsync(null);
        vm.FollowUpText = "Unsent next instruction";
        pending.SetResult(new() { Id = "next", Status = "queued" });
        await sending;
        Assert.Equal("Unsent next instruction", vm.FollowUpText);
    }

    [Fact]
    public async Task UncertainApprovalInvalidatesDetailRequestedBeforeFailure()
    {
        var service = new FakeService { Recovery = new() { RunId = "child-run", ConversationId = "child-chat", PendingApproval = new() { ApprovalRequestId = "approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } } };
        using var vm = Create(service);
        await vm.RefreshAsync();
        var card = Assert.Single(vm.Messages.OfType<ToolApprovalMessageViewModel>());
        var pending = new TaskCompletionSource<SubagentDetail>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Detail = () => pending.Task;
        var earlier = vm.RefreshAsync();
        service.FailDecisionOnce = true;
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)card.ApproveCommand).ExecuteAsync(null);
        pending.SetResult(new(service.Worker, [], [], service.Recovery));
        await earlier;
        Assert.True(card.NeedsRecovery);
        Assert.False(card.CanSubmitDecision);
    }

    [Theory]
    [InlineData(null, null, null, "durable-image")]
    [InlineData(null, "image", null, "durable-image")]
    [InlineData("image", "image", null, "durable-image")]
    [InlineData(null, "image", "durable-image", "durable-image")]
    [InlineData("image", null, "durable-image", "durable-image")]
    [InlineData("image", "image", "durable-image", null)]
    public async Task RecoveredMediaRetainsItsControlAndGainsTheCanonicalMediaIdentity(string? savedContentId, string? recoveredContentId, string? savedMediaId, string? recoveredMediaId)
    {
        var image = new MessageContentItem { Type = "image", ContentItemId = savedContentId, MediaId = savedMediaId, Url = "https://media.test/preview", UrlExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        var service = new FakeService { Transcript = [new() { Id = "message", Role = "assistant", Content = [image] }] };
        using var vm = Create(service);
        await vm.RefreshAsync();
        service.Recovery = new() { RunId = "run", ConversationId = "child-chat", PartialMessage = new() {
            MessageId = "message", ContentItems = [new() { Type = "image", ContentItemId = recoveredContentId, MediaId = recoveredMediaId }] } };
        await vm.RefreshAsync();
        var retained = Assert.Single(Assert.Single(vm.Messages).Content);
        Assert.Same(image, retained);
        Assert.Equal("durable-image", retained.MediaId);
        Assert.Equal(recoveredContentId ?? savedContentId, retained.ContentItemId);
        Assert.True(retained.HasSavedImage);
        Assert.Equal("https://media.test/preview", retained.Url);
    }

    [Theory]
    [InlineData("image", "image", "saved-content", "different-content")]
    [InlineData("image", "image", "different-content", "saved-content")]
    [InlineData("image", "audio", null, null)]
    [InlineData("audio", "image", null, null)]
    [InlineData("image", "audio", "content", "content")]
    [InlineData("audio", "image", "content", "content")]
    public async Task SharedMediaIdDoesNotMergeConflictingContentOrDifferentTypes(string savedType, string recoveredType, string? savedContentId, string? recoveredContentId)
    {
        var image = new MessageContentItem { Type = savedType, ContentItemId = savedContentId, MediaId = "shared-media" };
        var service = new FakeService { Transcript = [new() { Id = "message", Role = "assistant", Content = [image] }] };
        using var vm = Create(service);
        await vm.RefreshAsync();
        service.Recovery = new() { RunId = "run", ConversationId = "child-chat", PartialMessage = new()
        {
            MessageId = "message", ContentItems = [new() { Type = recoveredType, ContentItemId = recoveredContentId, MediaId = "shared-media" }],
        } };
        await vm.RefreshAsync();
        var content = Assert.Single(vm.Messages).Content;
        Assert.Equal(2, content.Count);
        Assert.Same(image, content[0]);
        Assert.Equal(savedContentId, image.ContentItemId);
        Assert.Equal(recoveredType, content[1].Type);
    }

    [Theory]
    [InlineData("audio", "original", "replacement")]
    [InlineData("audio", "replacement", "original")]
    [InlineData("video", "original", "replacement")]
    [InlineData("video", "replacement", "original")]
    public async Task EqualContentIdDoesNotReplaceAnEstablishedMediaResourceOrItsPlayingSource(string type, string savedMediaId, string recoveredMediaId)
    {
        var saved = new MessageContentItem { Type = type, ContentItemId = "content", MediaId = savedMediaId,
            Url = "https://media.test/original", UrlExpiresAt = DateTimeOffset.UtcNow.AddHours(1) };
        var service = new FakeService { Transcript = [new() { Id = "message", Role = "assistant", Content = [saved] }] };
        using var vm = Create(service);
        await vm.RefreshAsync();
        service.Recovery = new() { RunId = "run", ConversationId = "child-chat", PartialMessage = new()
        {
            MessageId = "message", ContentItems = [new() { Type = type, ContentItemId = "content", MediaId = recoveredMediaId,
                Url = "https://media.test/replacement", UrlExpiresAt = DateTimeOffset.UtcNow.AddHours(1) }],
        } };
        await vm.RefreshAsync();
        var content = Assert.Single(vm.Messages).Content;
        Assert.Equal(2, content.Count);
        Assert.Same(saved, content[0]);
        Assert.Equal(savedMediaId, saved.MediaId);
        Assert.Equal("https://media.test/original", saved.Url);
        Assert.Equal(recoveredMediaId, content[1].MediaId);
        Assert.Equal("https://media.test/replacement", content[1].Url);
        var media = Assert.Single(vm.Messages).MediaItems;
        Assert.Equal(2, media.Count);
        Assert.Same(saved, media[0]);
        Assert.Same(content[1], media[1]);
    }

    [Fact]
    public async Task RecoveryDoesNotPromoteADifferentEstablishedMediaIdentity()
    {
        var image = new MessageContentItem { Type = "image", MediaId = "first-image" };
        var service = new FakeService { Transcript = [new() { Id = "message", Role = "assistant", Content = [image] }] };
        using var vm = Create(service);
        await vm.RefreshAsync();
        service.Recovery = new() { RunId = "run", ConversationId = "child-chat", PartialMessage = new()
        {
            MessageId = "message", ContentItems = [new() { Type = "image", MediaId = "second-image" }],
        } };
        await vm.RefreshAsync();
        var content = Assert.Single(vm.Messages).Content;
        Assert.Equal(2, content.Count);
        Assert.Same(image, content[0]);
        Assert.Equal("first-image", content[0].MediaId);
        Assert.Equal("second-image", content[1].MediaId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OverviewUsesCanonicalIntermediateTextWithoutOptionalProjection(bool partial)
    {
        var progress = new MessageContentItem { Type = "intermediate_text", Text = "Visible current progress" };
        var service = new FakeService { Transcript = [new() { Id = "message", Role = "assistant",
            Content = [partial ? new() { Type = "text", Text = "Older output" } : progress] }] };
        if (partial) service.Recovery = new() { RunId = "run", ConversationId = "child-chat", PartialMessage = new() { MessageId = "message", ContentItems = [progress] } };
        using var vm = Create(service);
        await vm.RefreshAsync();
        Assert.Equal("Visible current progress", vm.LatestVisibleUpdate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetailInvalidation_RetriesAndRetainsUnmatchedVersions(bool remainsStale)
    {
        var service = new FakeService();
        var first = new TaskCompletionSource<SubagentDetail>(TaskCreationOptions.RunContinuationsAsynchronously);
        var newer = new SubagentDto { Id = "worker", ParentRunId = "parent-run", RootRunId = "parent-run", ConversationId = "child-chat", State = "open", Revision = 2 };
        var calls = 0;
        service.Detail = () => ++calls == 1 ? first.Task : Task.FromResult(new SubagentDetail(remainsStale ? service.Worker : newer, [],
            [new() { Id = "latest", Role = "assistant", Content = [new() { Type = "text", Text = "Finished" }] }], null));
        using var vm = Create(service);
        var refresh = vm.RefreshCommand.ExecuteAsync(null);
        vm.Update(newer);
        first.SetResult(new(service.Worker, [], [], null));
        await refresh;
        Assert.Equal(2, calls);
        Assert.Equal(remainsStale, vm.NeedsDetailRefresh);
        if (remainsStale)
        {
            service.Detail = () => Task.FromResult(new SubagentDetail(newer, [], [], null));
            await vm.RefreshCommand.ExecuteAsync(null);
            Assert.False(vm.NeedsDetailRefresh);
        }
        else Assert.Equal("latest", Assert.Single(vm.Messages).Id);
    }

    [Fact]
    public async Task Recovery_ToolWithoutInvocationIdMergesBySharedContentIdentity()
    {
        var tool = new MessageContentItem { Type = "tool_invocation", ContentItemId = "tool", ToolInvocationId = "invocation", Status = "started" };
        var service = new FakeService { Transcript = [new() { Id = "message", Role = "assistant", Content = [tool] }],
            Recovery = new() { RunId = "run", LatestSequence = 3, PartialMessage = new() { MessageId = "message", ContentItems =
                [new() { Type = "tool_invocation", ContentItemId = "tool", Status = "completed" }] } } };
        using var vm = Create(service);
        await vm.RefreshAsync();
        Assert.Same(tool, Assert.Single(Assert.Single(vm.Messages).Content));
        Assert.Equal("completed", tool.Status);
        Assert.Equal("invocation", tool.ToolInvocationId);
        await vm.RefreshAsync();
        Assert.Same(tool, Assert.Single(Assert.Single(vm.Messages).Content));
    }

    [Fact]
    public async Task Stop_RefreshesChangedCurrentWorkWithoutSilentlySwitchingTargets()
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "previous-run";
        using var vm = Create(service);
        service.Detail = () => Task.FromResult(new SubagentDetail(new() { Id = "worker", ParentRunId = "parent-run", RootRunId = "parent-run",
            ConversationId = "child-chat", State = "open", Revision = 2, CurrentRunId = "canonical-current" }, [], [], null));
        await vm.StopCommand.ExecuteAsync(null);
        Assert.Null(service.StoppedRunId);
        Assert.Contains("current turn changed", vm.Error);
        Assert.Equal(2, vm.ResourceRevision);
        await vm.StopCommand.ExecuteAsync(null);
        Assert.Equal("canonical-current", service.StoppedRunId);
    }

    [Theory]
    [InlineData("completed", 1, "Completed")]
    [InlineData("completed", 2, "Completed")]
    [InlineData("running", 2, "Working")]
    [InlineData("running", 1, "Working")]
    public async Task Overview_DoesNotKeepARecoveredApprovalAfterCanonicalProgress(string status, int revision, string expected)
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "child-run";
        service.Recovery = new() { RunId = "child-run", Status = "running", StatusDetail = "waiting_for_approval", LatestSequence = 1,
            PendingApproval = new() { ApprovalRequestId = "approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] } };
        using var vm = Create(service);
        await vm.RefreshAsync();
        Assert.Equal("Needs approval", vm.StatusLabel);
        vm.Update(new() { Id = "worker", ParentRunId = "parent-run", RootRunId = "parent-run", ConversationId = "child-chat", State = "open",
            Revision = revision, CurrentRunId = status == "running" ? "child-run" : null, LatestRunId = "child-run",
            CurrentRunStatus = status == "running" ? status : null, LatestRunStatus = status });
        Assert.Equal(expected, vm.StatusLabel);
    }

    [Theory]
    [InlineData("running", null, "Working")]
    [InlineData("completed", null, "Completed")]
    [InlineData("running", "waiting_for_approval", "Working")]
    public async Task RecoveryAfterOverviewClearsAnApprovalThatHasAlreadyBeenDecided(string status, string? detail, string expected)
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "child-run";
        service.Worker.CurrentRunStatus = "running";
        service.Worker.CurrentRunStatusDetail = "waiting_for_approval";
        service.Recovery = new() { RunId = "child-run", Status = status, StatusDetail = detail, LatestSequence = 12,
            PendingApproval = new() { ApprovalRequestId = "approval", Status = "approved" } };
        using var vm = Create(service);
        var activity = new SubagentActivityMessageViewModel("parent");
        activity.Workers.Add(vm);
        Assert.Equal(1, activity.ApprovalCount);
        await vm.RefreshAsync();
        Assert.Equal(expected, vm.StatusLabel);
        Assert.Equal(expected, vm.TaskStatusLabel);
        Assert.Equal(expected == "Working", vm.IsWorking);
        Assert.Equal(0, activity.ApprovalCount);
        Assert.Empty(vm.Messages.OfType<ToolApprovalMessageViewModel>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcknowledgedDecisionDoesNotReappearFromAStalePendingRecovery(bool approve)
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "child-run";
        service.Worker.CurrentRunStatus = "running";
        service.Worker.CurrentRunStatusDetail = "waiting_for_approval";
        string requestId = "approval";
        service.Detail = () => Task.FromResult(new SubagentDetail(service.Worker, [], [], new()
        {
            RunId = "child-run", ConversationId = "child-chat", Status = "running", StatusDetail = "waiting_for_approval", LatestSequence = 12,
            PendingApproval = new() { ApprovalRequestId = requestId, Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test" }] },
        }));
        using var vm = Create(service);
        vm.IsExpanded = true;
        await vm.RefreshCommand.ExecutionTask!;
        var card = Assert.Single(vm.Messages.OfType<ToolApprovalMessageViewModel>());
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)(approve ? card.ApproveCommand : card.RejectCommand)).ExecuteAsync(null);
        Assert.Equal("Confirming decision", vm.StatusLabel);
        Assert.Equal("Confirming decision", vm.TaskStatusLabel);
        Assert.False(vm.IsWorking);
        var activity = new SubagentActivityMessageViewModel("parent");
        activity.Workers.Add(vm);
        Assert.Equal(1, activity.ActiveCount);
        Assert.Equal(0, activity.ApprovalCount);
        Assert.DoesNotContain(vm.Messages.OfType<ToolApprovalMessageViewModel>(), pending => pending.CanSubmitDecision);
        Assert.Equal(("child-run", 12), service.Watched);
        await vm.RefreshAsync();
        Assert.Equal("Confirming decision", vm.StatusLabel);
        Assert.DoesNotContain(vm.Messages.OfType<ToolApprovalMessageViewModel>(), pending => pending.CanSubmitDecision);

        requestId = "next-approval";
        await vm.RefreshAsync();
        Assert.Equal("Needs approval", vm.StatusLabel);
        Assert.Equal("next-approval", Assert.Single(vm.Messages.OfType<ToolApprovalMessageViewModel>()).Approval.ApprovalRequestId);
        Assert.True(service.WatchToken.IsCancellationRequested);
    }

    [Theory]
    [InlineData(true, "Approved")]
    [InlineData(false, "Rejected")]
    public async Task AcknowledgedDecisionUpdatesOnlyTheExactChildToolAndSurvivesStaleTranscript(bool approve, string expected)
    {
        var service = new FakeService();
        service.Worker.CurrentRunId = "child-run";
        service.Detail = () => Task.FromResult(new SubagentDetail(service.Worker, [],
            [new() { Id = "old-message", Role = "assistant", Content = [new() { Type = "tool_invocation", ToolInvocationId = "ti_canonical", Status = "requires_approval" }] }], new()
            {
                RunId = "child-run", ConversationId = "child-chat", Status = "running", StatusDetail = "waiting_for_approval", LatestSequence = 12,
                PendingApproval = new() { ApprovalRequestId = "approval", Status = "pending", GatedToolCalls = [new() { ToolName = "harmless_test", ProviderCallId = "provider-call" }] },
                PartialMessage = new() { MessageId = "current-message", ContentItems = [
                    new() { Type = "tool_invocation", ToolInvocationId = "ti_canonical", ContentItemId = "canonical-content", Status = "requires_approval" },
                    new() { Type = "tool_invocation", ToolInvocationId = "other-call", Status = "requires_approval", PendingApproval = new() { ApprovalRequestId = "other-request", Status = "pending" } }] },
            }));
        using var vm = Create(service);
        await vm.RefreshAsync();
        var card = Assert.Single(vm.Messages.OfType<ToolApprovalMessageViewModel>());
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)(approve ? card.ApproveCommand : card.RejectCommand)).ExecuteAsync(null);
        await vm.RefreshAsync();
        var tools = vm.Messages.Single(message => message.Id == "current-message").Content;
        Assert.Equal(expected, tools[0].ToolStatusLabel);
        Assert.Equal("Needs approval", tools[1].ToolStatusLabel);
        Assert.Equal("Needs approval", vm.Messages.Single(message => message.Id == "old-message").Content.Single().ToolStatusLabel);
    }

    private static SubagentWorkerViewModel Create(FakeService service)
    {
        var value = new SubagentWorkerViewModel(service.Worker, service, new Factory(), new Dispatcher(), new Clipboard());
        value.SetActiveParent("parent");
        return value;
    }
    private sealed class Factory : IChatMessageViewModelFactory
    {
        public ChatMessageViewModel CreateViewModelFromDto(ChatMessageDto dto) => new(dto);
        public T CreateViewModel<T>(ChatMessageDto dto) where T : ChatMessageViewModel => throw new NotSupportedException();
    }
    private sealed class Dispatcher : IDispatcherService { public Task RunOnUIThreadAsync(Action action) { action(); return Task.CompletedTask; } }
    private sealed class Clipboard : IWindowsClipboardService
    {
        public void CopyToClipboard(ChatMessageDto message) { }
        public void CopyToClipboard(string text) { }
        public Task<byte[]?> GetImageFromClipboardAsync() => Task.FromResult<byte[]?>(null);
        public Task<byte[]?> GetImageFromClipboardAsPngAsync() => Task.FromResult<byte[]?>(null);
    }
    private sealed class FakeService : ISubagentsService
    {
        public SubagentDto Worker { get; } = new() { Id = "worker", ParentRunId = "parent-run", RootRunId = "parent-run", ConversationId = "child-chat", State = "open", Revision = 1 };
        public RunRecoveryResponseDto? Recovery { get; set; }
        public List<ChatMessage> Transcript { get; set; } = [];
        public bool FailFollowUpOnce { get; set; }
        public Task<RunDto>? PendingFollowUp { get; set; }
        public bool FailDecisionOnce { get; set; }
        public bool CleanWatch { get; set; }
        public bool FailDetailAfterDecision { get; set; }
        public Func<Task<SubagentDetail>>? Detail { get; set; }
        public List<(string Id, string Text, string Key)> FollowUps { get; } = [];
        public (string RunId, string ConversationId, string RequestId, bool Approve)? LastDecision { get; private set; }
        public string? StoppedRunId { get; private set; }
        public string? ClosedWorkerId { get; private set; }
        public (string RunId, int Cursor)? Watched { get; private set; }
        public CancellationToken WatchToken { get; private set; }
        public Task<IReadOnlyList<SubagentActivity>> ListActivitiesAsync(string conversationId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<SubagentActivity>>([]);
        public Task<SubagentDetail> GetDetailAsync(string id, CancellationToken cancellationToken = default) =>
            Detail?.Invoke() ?? (FailDetailAfterDecision && LastDecision != null ? Task.FromException<SubagentDetail>(new HttpRequestException("Recovery offline")) : Task.FromResult(new SubagentDetail(Worker, [], Transcript, Recovery)));
        private SubagentFollowUpOperation? pendingInstruction;
        public SubagentFollowUpOperation? GetPendingFollowUp(string id) => pendingInstruction;
        public async Task<RunDto> FollowUpAsync(string id, string text, string idempotencyKey, CancellationToken cancellationToken = default)
        {
            pendingInstruction ??= new(text, idempotencyKey);
            FollowUps.Add((id, text, idempotencyKey));
            if (FailFollowUpOnce) { FailFollowUpOnce = false; throw new HttpRequestException("Response lost"); }
            var run = await (PendingFollowUp ?? Task.FromResult(new RunDto { Id = "child-next", ConversationId = "child-chat", Status = "queued" }));
            pendingInstruction = null;
            return run;
        }
        public Task StopAsync(string runId, CancellationToken cancellationToken = default) { StoppedRunId = runId; return Task.CompletedTask; }
        public Task<SubagentDto> CloseAsync(string id, CancellationToken cancellationToken = default)
        {
            ClosedWorkerId = id;
            return Task.FromResult(new SubagentDto { Id = id, ParentRunId = Worker.ParentRunId, ConversationId = Worker.ConversationId, State = "closed", Revision = Worker.Revision + 1 });
        }
        public Task DecideApprovalAsync(string runId, string conversationId, string approvalRequestId, bool approve, CancellationToken cancellationToken = default) { if (FailDecisionOnce) { FailDecisionOnce = false; throw new HttpRequestException("Decision response lost"); } LastDecision = (runId, conversationId, approvalRequestId, approve); return Task.CompletedTask; }
        public async Task WatchRunAsync(string runId, int afterSequence, Func<Task> changed, CancellationToken cancellationToken = default)
        { Watched = (runId, afterSequence); WatchToken = cancellationToken; if (!CleanWatch) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
    }
}
