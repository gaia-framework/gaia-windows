using System.Net;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Subagents;
using Gaia.Sdk.Media;
using GaiaDesktop.Services.Media;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.ViewModels.Subagents;
using GaiaDesktop.Services.Subagents;

namespace GaiaDesktop.Tests.Subagents;

public sealed partial class SubagentsClientTests
{
    [Fact]
    public async Task TeamDiscoveryHidesUnsupportedOlderServers()
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        Assert.Null(await teams.GetCapabilitiesAsync());
        var settings = new AgentTeamSettingsViewModel();
        await settings.LoadAsync(teams, CancellationToken.None);
        Assert.False(settings.Available);
        Assert.False(settings.UseTeam);
    }

    [Fact]
    public async Task LateInheritedPresetShowsTheUnavailableTeamUntilTheUserChangesIt()
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(Json("""{"enabled":true,"presets":[]}"""))));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var model = new AgentTeamSettingsViewModel();
        await model.LoadAsync(teams, CancellationToken.None);

        model.Restore(new(true) { Mode = "team", TeamId = "missing" });
        Assert.Equal("missing", model.Selected.Id);
        Assert.False(model.HasPreset);
        Assert.Contains("unavailable", model.Notice);
        Assert.Equal("missing", model.Build(true).TeamId);

        model.Selected = model.Presets[0];
        Assert.Null(model.Build(true).TeamId);
        Assert.Empty(model.Notice);
    }

    [Fact]
    public async Task TeamEditorPreservesSelectionOnCancelAndSavesNamedRolesWithinServerLimit()
    {
        var assistantOptions = TeamAssistantOption.From([new() { Id = "assist", Name = "Reviewer", Model = "provider/model" }]);
        Assert.Equal("Reviewer · provider/model", assistantOptions[1].Label);
        var original = new TeamPreset("preset", "Team", [new("role", "Reviewer", "unavailable")], 1);
        var presets = new List<TeamPreset> { original };
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                var created = new TeamPreset("new", body.RootElement.GetProperty("name").GetString()!,
                    body.RootElement.GetProperty("roles").Deserialize<TeamRole[]>(GaiaJson.Options)!, 1);
                presets.Add(created);
                return Json(JsonSerializer.Serialize(created, GaiaJson.Options));
            }
            return Json(JsonSerializer.Serialize(new TeamCapabilities(true, false, presets, new(1, 2, 3, false, 0)), GaiaJson.Options));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var model = new AgentTeamSettingsViewModel();
        model.Restore(new(true) { Mode = "team", TeamId = "preset" });
        await model.LoadAsync(teams, CancellationToken.None);
        model.EditPresetCommand.Execute(null);
        Assert.Equal("unavailable", Assert.Single(model.Roles).Assistant.Id);
        model.NewPresetCommand.Execute(null);
        model.ResetEditorCommand.Execute(null);
        Assert.Equal("preset", model.Build(true).TeamId);
        model.NewPresetCommand.Execute(null);
        model.AddRoleCommand.Execute(null);
        Assert.Contains("up to 1", model.Notice);
        var role = Assert.Single(model.Roles);
        model.Name = "Research team";
        role.Name = "First reviewer";
        role.Assistant = assistantOptions[1];
        await model.SaveCommand.ExecuteAsync(null);
        Assert.Equal("new", model.Build(true).TeamId);
        Assert.Equal(new TeamRole("firstreviewer", "First reviewer", "assist"), Assert.Single(model.Selected.Roles));
        Assert.False(model.Editing);
    }

    [Fact]
    public async Task ManualTasksChooseDistinctFreshRolesAndRejectCyclicDependencies()
    {
        var edits = new List<TeamEdit>();
        var board = new TeamBoard("parent", "Check", 2, "active",
            [new("review", "Review", null, "worker")],
            [new("A", "review", "Check", "Evidence", [], 1, "ready", []),
             new("B", "review", "Summarize", "Report", ["A"], 1, "waiting", [])], 0, [], new(3, 2, 3, false, 0));
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/agent-teams") return Json("""{"enabled":true,"messaging":true,"presets":[]}""");
            if (request.Method == HttpMethod.Post)
                edits.Add(JsonSerializer.Deserialize<TeamEdit>(await request.Content!.ReadAsStringAsync(), GaiaJson.Options)!);
            return Json(JsonSerializer.Serialize(board, GaiaJson.Options));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Check", "active", true)], []);
        await model.InitializeAsync("parent");
        Assert.False(model.Messaging);
        Assert.Equal("B", Assert.Single(model.Dependents).Task.Key);
        model.EditTaskCommand.Execute(null);
        Assert.Equal("review", model.Role?.Role?.Key);
        Assert.Single(model.Dependencies).Include = true;
        await model.SaveTaskCommand.ExecuteAsync(null);
        Assert.Empty(edits);
        Assert.Contains("cycle", model.Notice);
        model.SelectedTask = model.Tasks[1];
        Assert.Equal("A", Assert.Single(model.Links).Task.Key);
        model.FollowUpCommand.Execute(null);
        Assert.Equal("worker", model.Role?.Role?.SubagentId);
        model.ClearEditorCommand.Execute(null);
        model.TaskKey = "C";
        model.Instructions = "Verify";
        model.Acceptance = "Confirmed independently";
        model.Dependencies[0].Include = true;
        await model.SaveTaskCommand.ExecuteAsync(null);
        var edit = Assert.Single(edits);
        var fresh = Assert.Single(edit.Roles!);
        Assert.Null(fresh.SubagentId);
        Assert.StartsWith("fresh_", fresh.Key);
        var spec = Assert.Single(edit.Tasks!);
        Assert.Equal(fresh.Key, spec.Role);
        Assert.Equal("A", Assert.Single(spec.DependsOn));
    }

    [Fact]
    public async Task PeerMessageRetrievalTracksExactAssignmentsAndClosedBoards()
    {
        var start = DateTimeOffset.UnixEpoch;
        var note = new TeamNote("1", "A", "B", "Verify", start) { SenderRunId = "source", RecipientRunId = "old" };
        var board = new TeamBoard("parent", "Review", 3, "active", [new("review", "Review")],
            [new("A", "review", "Check", "Evidence", [], 1, "assigned", [new(1, "one", "source", "running", [])]),
             new("B", "review", "Compare", "Report", [], 3, "assigned", [
                 new(1, "two", "old", "completed", []),
                 new(2, "two", "finished", "running", []) { CompletedAt = 1000 },
                 new(3, "two", "current", "running", []),
             ])], 0, [
                note,
                note with { Id = "2", RecipientRunId = "finished" },
                note with { Id = "3", RecipientRunId = "current" },
                note with { Id = "4", RecipientRunId = null },
                note with { Id = "5", DeliveredAt = start.AddSeconds(1) },
             ]);
        using var http = new HttpClient(new Handler(request => Task.FromResult(Json(
            request.RequestUri!.AbsolutePath == "/agent-teams" ? """{"enabled":true,"messaging":true,"presets":[]}"""
                : JsonSerializer.Serialize(board, GaiaJson.Options)))));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Review", "active", true)], []);
        await model.InitializeAsync("parent");

        Assert.Equal("A · Attempt 1 → B · Attempt 1", model.Notes[0].Route);
        Assert.EndsWith("Unretrieved", model.Notes[0].Delivery);
        Assert.EndsWith("Unretrieved", model.Notes[1].Delivery);
        Assert.EndsWith("Pending retrieval", model.Notes[2].Delivery);
        Assert.EndsWith("Retrieval unknown", model.Notes[3].Delivery);

        board = board with { Status = "sealed" };
        await model.PollAsync(CancellationToken.None);
        Assert.True(model.ShouldPoll);
        Assert.False(model.Active);
        Assert.EndsWith("Pending retrieval", model.Notes[2].Delivery);

        board = board with { Status = "partial" };
        await model.PollAsync(CancellationToken.None);
        Assert.False(model.ShouldPoll);
        Assert.All(model.Notes.Take(4), row => Assert.EndsWith("Unretrieved", row.Delivery));
        Assert.Contains("Retrieved", model.Notes[4].Delivery);
    }

    [Fact]
    public async Task AcceptedFindingsPublishOnlyExplicitlySelectedReadyLibraryFiles()
    {
        TeamDecision? decision = null;
        var board = new TeamBoard("parent", "Review", 3, "active", [new("review", "Review")],
            [new("A", "review", "Check", "Evidence", [], 3, "review", [new(1, "worker", "child", "completed", [])])], 0, []);
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/agent-teams") return Json("""{"enabled":true,"presets":[]}""");
            if (request.RequestUri.AbsolutePath == "/media")
                return request.RequestUri.Query.Contains("cursor=", StringComparison.Ordinal)
                    ? Json("""{"items":[{"id":"file2","fileName":"Totals","status":"ready"},{"id":"file3","fileName":"Costs","status":"ready"}]}""")
                    : Json("""{"items":[{"id":"file1","fileName":"Venue","status":"ready"},{"id":"ignore","status":"processing"}],"nextCursor":"more"}""");
            if (request.Method == HttpMethod.Post)
                decision = JsonSerializer.Deserialize<TeamDecision>(await request.Content!.ReadAsStringAsync(), GaiaJson.Options);
            return Json(JsonSerializer.Serialize(board, GaiaJson.Options));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var media = new MediaService(new MediaClient(http, new Endpoint(), new Token(), new Refresh()));
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Review", "active", true)], [], media: media);
        await model.InitializeAsync("parent");
        var finding = Assert.IsType<TeamFindingEditor>(model.SummaryFinding);
        await finding.BrowseMediaCommand.ExecuteAsync(null);
        Assert.False(Assert.Single(finding.Media).Include);
        await finding.BrowseMediaCommand.ExecuteAsync(null);
        Assert.Equal(3, finding.Media.Count);
        Assert.False(finding.CanBrowse);
        finding.Media[1].Include = true;
        model.Reason = "Checked";
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.Null(decision);
        model.Finding = "Attached totals";
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.Equal("file2", Assert.Single(Assert.Single(decision!.Findings!).MediaIds!));
    }

    [Fact]
    public async Task ApprovalNavigationTracksOnlyTheCurrentlyWaitingChild()
    {
        var board = new TeamBoard("parent", "Review", 2, "active", [new("review", "Review")],
            [new("A", "review", "Check", "Evidence", [], 2, "assigned",
                [new(1, "worker", "prior", "completed", []), new(2, "worker", "current", "running", [])])], 0, []);
        using var http = new HttpClient(new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/agent-teams"
            ? Json("""{"enabled":true,"presets":[]}""") : Json(JsonSerializer.Serialize(board, GaiaJson.Options)))));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        var dto = new SubagentDto
        {
            Id = "worker", State = "open", Name = "Reviewer", CurrentRunId = "current",
            CurrentRunStatus = "running", CurrentRunStatusDetail = "waiting_for_approval"
        };
        using var worker = new SubagentWorkerViewModel(dto, workers, null!, null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Review", "active", true)], [worker]);
        await model.InitializeAsync("parent");
        Assert.Equal("current", Assert.Single(model.Approvals).Target.ChildRunId);
        Assert.False(model.CanAccept);
        dto.CurrentRunId = "other";
        worker.Update(dto);
        Assert.False(model.NeedsApproval);
    }

    [Fact]
    public async Task ActivityTargetsOnlyTheExactRecordedAttemptAndAcceptancePublishesSelectedFindings()
    {
        TeamDecision? decision = null;
        var now = DateTimeOffset.UtcNow;
        var events = new TeamEvents([new(1, 1, "review", "lead", now, "A", ChildRunId: "first", Attempt: 1),
            new(2, 2, "review", "lead", now, "A"), new(3, 3, "review", "lead", now, "A", ChildRunId: "first", Attempt: 2),
            new(4, 3, "send", "worker", now, "A"), new(5, 3, "inbox", "worker", now, "B")]);
        var board = new TeamBoard("parent", "Review", 3, "active", [new("review", "Review")],
            [new("A", "review", "Check", "Evidence", [], 3, "review",
                [new(1, "worker", "first", "completed", []), new(2, "worker", "second", "completed", [])])], 5, []);
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/agent-teams") return Json("""{"enabled":true,"presets":[]}""");
            if (request.RequestUri.AbsolutePath.EndsWith("/events", StringComparison.Ordinal))
                return Json(JsonSerializer.Serialize(events, GaiaJson.Options));
            if (request.Method == HttpMethod.Post)
                decision = JsonSerializer.Deserialize<TeamDecision>(await request.Content!.ReadAsStringAsync(), GaiaJson.Options);
            return Json(JsonSerializer.Serialize(board, GaiaJson.Options));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Review", "active", true)], []);
        await model.InitializeAsync("parent");
        Assert.Equal("first", Assert.Single(model.Events, item => item.CanOpen).Target?.ChildRunId);
        Assert.Equal("Received messages · B", model.Events[0].Text);
        Assert.Equal("Sent a message · A", model.Events[1].Text);
        Assert.Contains("Needs review", model.TaskSummary);
        model.Reason = "Checked";
        model.Finding = "Summary";
        model.AddFindingCommand.Execute(null);
        var extra = Assert.Single(model.AdditionalFindings);
        extra.Key = "summary";
        extra.Text = "Check A";
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.Null(decision);
        extra.Key = "coverage";
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.Equal("second", decision?.ChildRunId);
        Assert.Equal(["summary", "coverage"], decision!.Findings!.Select(item => item.Key));
    }

    [Fact]
    public async Task PresetsAreAccountScopedAndDoNotSaveWorkerHistory()
    {
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.Equal("operation", request.Headers.GetValues("Idempotency-Key").Single());
            if (request.Method == HttpMethod.Delete)
            {
                Assert.Equal("/agent-teams/template?expectedRevision=2", request.RequestUri!.PathAndQuery);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            var body = await request.Content!.ReadAsStringAsync();
            Assert.DoesNotContain("subagentId", body);
            Assert.DoesNotContain("bindingRevision", body);
            Assert.Contains("assistantId", body);
            return Json("""{"id":"template","name":"Export","revision":2,"roles":[]}""");
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var preset = await teams.CreatePresetAsync("Export", [new("review", "Review", "assistant", "old-worker", 3)], "operation");
        await teams.DeletePresetAsync(preset.Id, preset.Revision, "operation");
    }

    [Fact]
    public async Task AssignmentRetainsItsKeyAndEvidenceAcrossARefresh()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.Equal("assign", request.Headers.GetValues("Idempotency-Key").Single());
            Assert.Equal("/runs/parent%2Fid/team/tasks/B/attempts", request.RequestUri!.PathAndQuery);
            requests.Add(await request.Content!.ReadAsStringAsync());
            return requests.Count == 1 ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : Json("""{"key":"B","revision":3,"attempt":1,"childRunId":"child","subagentId":"worker"}""");
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var receipt = await teams.AssignAsync("parent/id", "B", new(2, 1, [new("A", 4, "summary")]), "assign");
        Assert.Equal("child", receipt.ChildRunId);
        Assert.Equal(requests[0], requests[1]);
        Assert.Contains("\"taskKey\":\"A\"", requests[0]);
        Assert.Contains("\"revision\":4", requests[0]);
    }

    [Fact]
    public async Task LostDecisionRetriesTheOriginalAttemptAndParentAfterNavigation()
    {
        var submitted = new List<(string Path, string Key, string Body)>();
        using var http = new HttpClient(new Handler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/agent-teams") return Json("""{"enabled":true,"presets":[]}""");
            if (request.Method == HttpMethod.Post)
            {
                submitted.Add((path, request.Headers.GetValues("Idempotency-Key").Single(), await request.Content!.ReadAsStringAsync()));
                if (submitted.Count == 1) throw new HttpRequestException("Response lost");
            }
            var parent = path.Split('/')[2];
            var board = new TeamBoard(parent, "Verify", 1, "active", [new("review", "Review")],
                [new("A", "review", "Check", "Verified", [], 2, "review", [new(1, "worker", "child", "completed", [])]),
                 new("B", "review", "Read", "Evidence", [], 1, "ready", [])], 0, []);
            return Json(JsonSerializer.Serialize(board, GaiaJson.Options));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers,
            [new("first", "Verify", "active", true), new("other", "Other", "active", true)], []);
        await model.InitializeAsync("first");
        model.Reason = "Checked";
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.Contains("decision for A", model.RetryLabel);
        model.Parent = model.Parents[1];
        Assert.Empty(model.RetryLabel);
        model.Parent = model.Parents[0];
        model.SelectedTask = model.Tasks[1];
        await model.RetryCommand.ExecuteAsync(null);
        Assert.Equal(2, submitted.Count);
        Assert.Equal(submitted[0], submitted[1]);
        Assert.Equal("/runs/first/team/tasks/A/decisions", submitted[1].Path);
        Assert.Contains("child", submitted[1].Body);
        Assert.Equal("B", model.SelectedTask?.Key);
        Assert.Empty(model.RetryLabel);
    }

    [Fact]
    public async Task BackgroundPollingLeavesTheEditorInteractiveAndYieldsToParentChanges()
    {
        var waiting = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstReads = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/agent-teams") return Task.FromResult(Json("""{"enabled":true,"presets":[]}"""));
            var id = path.Split('/')[2];
            if (id == "first" && ++firstReads == 2) return waiting.Task;
            var board = new TeamBoard(id, id, 1, "active", [], [], 0, []);
            return Task.FromResult(Json(JsonSerializer.Serialize(board, GaiaJson.Options)));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers,
            [new("first", "First", "active", true), new("second", "Second", "active", true)], []);
        await model.InitializeAsync("first");
        var scheduled = model.PollAsync(CancellationToken.None);
        Assert.False(scheduled.IsCompleted);
        Assert.True(model.Ready);
        await model.InitializeAsync("second");
        waiting.SetResult(Json(JsonSerializer.Serialize(new TeamBoard("first", "stale", 2, "active", [], [], 0, []), GaiaJson.Options)));
        await scheduled;
        Assert.Equal("second", model.Objective);
        Assert.Empty(model.Notice);
    }

    [Fact]
    public async Task BackgroundEventsKeepTheReviewDraftOnlyForTheObservedTaskRevision()
    {
        var revision = 1;
        var taskRevision = 1;
        var childId = "child";
        using var http = new HttpClient(new Handler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/agent-teams")
                return Task.FromResult(Json("""{"enabled":true,"messaging":true,"presets":[]}"""));
            var board = new TeamBoard("parent", "Verify", revision, "active", [new("review", "Review")],
                [new("A", "review", "Check", "Verified", [], taskRevision, "review",
                    [new(1, "worker", childId, "completed", [], "Validated")])], 0,
                [new("note", "A", "B", "Read the evidence", DateTimeOffset.UtcNow)]);
            return Task.FromResult(Json(JsonSerializer.Serialize(board, GaiaJson.Options)));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Verify", "active", true)], []);
        await model.InitializeAsync("parent");
        model.Reason = "Test passed";
        model.Finding = "The result is reproducible";
        revision++;
        await model.RefreshAsync();
        var note = Assert.Single(model.Notes);
        Assert.Equal("Read the evidence", note.Text);
        Assert.Equal("Review (A) → B", note.Route);
        Assert.EndsWith("Retrieval unknown", note.Delivery);
        Assert.Equal("View peer messages (1)", model.MessageLink);
        Assert.Equal("Test passed", model.Reason);
        Assert.Equal("The result is reproducible", model.Finding);
        childId = "replacement";
        revision++;
        await model.RefreshAsync();
        Assert.Empty(model.Reason);
        Assert.Empty(model.Finding);
        model.Reason = "Checked replacement";
        model.Finding = "Updated evidence";
        revision++;
        taskRevision++;
        await model.RefreshAsync();
        Assert.Empty(model.Reason);
        Assert.Empty(model.Finding);
        Assert.False(model.CanInspect("unavailable"));
        Assert.Contains("unavailable", model.Notice);
    }

    [Fact]
    public async Task DecisionUsesExactReviewedAttemptThenRefreshesOnConflict()
    {
        var reviewed = false;
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/agent-teams") return Json("""{"enabled":true,"messaging":true,"presets":[]}""");
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/runs/parent/team/tasks/A/decisions", request.RequestUri.AbsolutePath);
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                Assert.Equal("accept", body.RootElement.GetProperty("decision").GetString());
                Assert.Equal("child", body.RootElement.GetProperty("childRunId").GetString());
                Assert.Equal(3, body.RootElement.GetProperty("expectedTaskRevision").GetInt32());
                Assert.Equal(2, body.RootElement.GetProperty("attempt").GetInt32());
                reviewed = true;
                return new HttpResponseMessage(HttpStatusCode.Conflict);
            }
            var board = new TeamBoard("parent", "Verify", reviewed ? 4 : 3, "active", [new("review", "Review")],
                [new("A", "review", "Check", "Verified", [], reviewed ? 4 : 3, reviewed ? "blocked" : "review",
                    [new(2, "worker", "child", "completed", [], "Validated")])], 0, []);
            return Json(JsonSerializer.Serialize(board, GaiaJson.Options));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Verify", "active", true)], []);
        await model.InitializeAsync("parent");
        Assert.True(model.CanAccept);
        Assert.Contains("Validated", model.EvidenceSummary);
        model.Reason = "Test passed";
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.True(reviewed);
        Assert.False(model.CanAccept);
        Assert.Equal("blocked", model.SelectedTask?.State);
        Assert.Contains("plan changed", model.Notice);
    }

    [Fact]
    public async Task Spawn_RetainsOperationKeyAcrossAuthenticationRefresh()
    {
        var requests = new List<(string Path, string? Token, string Key, string Body)>();
        var client = CreateClient(async request =>
        {
            requests.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.Parameter,
                request.Headers.GetValues("Idempotency-Key").Single(), await request.Content!.ReadAsStringAsync()));
            return requests.Count == 1 ? new(HttpStatusCode.Unauthorized) : Json("{\"id\":\"worker\",\"state\":\"open\"}");
        });
        var input = new SpawnSubagentRequest { Name = "\uFEFF  File reviewer  \uFEFF", Task = "Inspect files" };
        var worker = await client.SpawnAsync("parent/id", input, "original-key");
        Assert.Equal("worker", worker.Id);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request => Assert.Equal("original-key", request.Key));
        Assert.All(requests, request => Assert.Equal("/runs/parent%2Fid/subagents", request.Path));
        Assert.Equal(requests[0].Body, requests[1].Body);
        Assert.Equal("token", requests[0].Token);
        Assert.Equal("renewed-token", requests[1].Token);
        Assert.Equal("Inspect files", JsonDocument.Parse(requests[0].Body).RootElement.GetProperty("task").GetString());
        Assert.Equal("File reviewer", JsonDocument.Parse(requests[0].Body).RootElement.GetProperty("name").GetString());
        Assert.Equal("\uFEFF  File reviewer  \uFEFF", input.Name);
    }

    [Theory]
    [InlineData("\u0085Reviewer")]
    [InlineData("Reviewer\u0085")]
    [InlineData("Reviewer\nSecond")]
    [InlineData("Reviewer\tSecond")]
    [InlineData("Reviewer\u2028Second")]
    [InlineData("Reviewer\u2029Second")]
    [InlineData("Reviewer\u0000Second")]
    [InlineData("\uFEFF \uFEFF")]
    public async Task SpawnRejectsInvalidNamesBeforeHttp(string name)
    {
        var requests = 0;
        var client = CreateClient(_ => { requests++; return Task.FromResult(Json("{}")); });
        await Assert.ThrowsAsync<ArgumentException>(() => client.SpawnAsync("parent", new() { Name = name, Task = "Inspect" }, "operation"));
        Assert.Equal(0, requests);
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public async Task SpawnNameLimitCountsUtf16CodeUnits(int emojiCount, bool valid)
    {
        var requests = 0;
        var client = CreateClient(_ => { requests++; return Task.FromResult(Json("{\"id\":\"worker\"}")); });
        var name = string.Concat(Enumerable.Repeat("🔎", emojiCount));
        if (valid) await client.SpawnAsync("parent", new() { Name = name, Task = "Inspect" }, "operation");
        else await Assert.ThrowsAsync<ArgumentException>(() => client.SpawnAsync("parent", new() { Name = name, Task = "Inspect" }, "operation"));
        Assert.Equal(valid ? 1 : 0, requests);
    }

    [Theory]
    [InlineData("{\"id\":\"worker\",\"name\":\"File reviewer 🔎\"}", "File reviewer 🔎")]
    [InlineData("{\"id\":\"worker\"}", null)]
    public async Task WorkerNameDeserializesWithoutBreakingLegacyResponses(string body, string? expected)
    {
        var client = CreateClient(_ => Task.FromResult(Json(body)));
        Assert.Equal(expected, (await client.GetAsync("worker")).Name);
    }

    [Fact]
    public async Task FollowUp_UsesOrdinaryRunAndCallerOperationIdentity()
    {
        var keys = new List<string>();
        var client = CreateClient(request =>
        {
            Assert.Equal("/subagents/worker%2Fid/runs", request.RequestUri!.PathAndQuery);
            keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            return Task.FromResult(Json("{\"id\":\"child-run\",\"conversationId\":\"child-chat\",\"status\":\"queued\"}"));
        });
        var request = new SubagentRunRequest { Content = [new() { Type = "text", Text = "Continue" }] };
        var first = await client.CreateRunAsync("worker/id", request, "same-operation");
        await client.CreateRunAsync("worker/id", request, "same-operation");
        Assert.Equal("child-run", first.Id);
        Assert.Equal("child-chat", first.ConversationId);
        Assert.Equal(["same-operation", "same-operation"], keys);
    }

    [Fact]
    public async Task Lists_EncodePaginationAndPreserveEnvelope()
    {
        var paths = new List<string>();
        var client = CreateClient(request =>
        {
            paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(Json("{\"subagents\":[],\"runs\":[],\"nextCursor\":\"next\"}"));
        });
        Assert.Equal("next", (await client.ListAsync("parent/id", "cursor/1", 20)).NextCursor);
        Assert.Equal("next", (await client.ListRunsAsync("worker/id", "cursor/1", 20)).NextCursor);
        await client.GetAsync("worker/id");
        await client.CloseAsync("worker/id");
        Assert.Equal(["/runs/parent%2Fid/subagents?limit=20&cursor=cursor%2F1", "/subagents/worker%2Fid/runs?limit=20&cursor=cursor%2F1", "/subagents/worker%2Fid", "/subagents/worker%2Fid/close"], paths);
    }

    [Fact]
    public async Task Conflict_RetainsApiErrorCode()
    {
        var client = CreateClient(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent("{\"code\":\"subagent_busy\",\"message\":\"A turn is already running\"}") }));
        var error = await Assert.ThrowsAsync<GaiaApiException>(() => client.CreateRunAsync("worker", new(), "operation"));
        Assert.Equal("subagent_busy", error.Code);
        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
    }

    [Fact]
    public void Delegation_PreservesLegacyOmissionAndExplicitOptOut()
    {
        var legacy = JsonSerializer.Serialize(new UpdateConversationParams { Id = "chat" }, GaiaJson.Options);
        var optedOut = JsonSerializer.Serialize(new UpdateConversationParams { Id = "chat", Delegation = new() { Enabled = false } }, GaiaJson.Options);
        Assert.DoesNotContain("delegation", legacy, StringComparison.Ordinal);
        Assert.Contains("\"delegation\":{\"enabled\":false}", optedOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunCreation_OmitsTheLegacySubagentHeader()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/runs", request.RequestUri!.PathAndQuery);
            Assert.False(request.Headers.Contains("X-GAIA-Capabilities"));
            return Task.FromResult(Json("{\"runId\":\"parent\",\"conversationId\":\"chat\",\"status\":\"queued\"}"));
        }));
        var client = new Gaia.Sdk.Runs.RunsClient(http, new Endpoint(), new Token(), new Refresh());

        var run = await client.CreateRunAsync(new CreateRunRequestDto { ConversationId = "chat", Content = [new() { Type = "text", Text = "Hello" }] });

        Assert.Equal("parent", run.RunId);
    }

    private static SubagentsClient CreateClient(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) => new(new HttpClient(new Handler(callback)), new Endpoint(), new Token(), new Refresh());
    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => callback(request);
    }
    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test"; }
    private sealed class Token : IGaiaTokenProvider { public string? GetAccessToken() => "token"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler { public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("renewed-token"); }
}
