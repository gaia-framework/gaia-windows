using System.Text.Json;
using System.Text.Json.Nodes;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Core;
using Gaia.Sdk.Subagents;
using GaiaDesktop.Services.Subagents;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Subagents;

namespace GaiaDesktop.Tests.Subagents;

public sealed partial class SubagentsClientTests
{
    [Fact]
    public async Task SaveTemplatePreservesUnknownFieldsAndNeverSendsWorkerBindings()
    {
        const string original = """
            {"id":"team","revision":4,"name":"Team","strategy":"supervised","strictRoles":true,"later":true,
             "roles":[{"name":"Writer","key":"write","assistantId":"a","subagentId":"w","bindingRevision":7,"later":1}],
             "objective":"Inspect","tasks":[{"role":"write","key":"check","instructions":"Review","acceptance":"OK",
                "dependsOn":[],"expectedResult":"42","requiredFindings":["summary"],"resources":["docs"],"later":"value"}]}
            """;
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return Json("""{"enabled":true,"messaging":true,"coordinationVersion":1,"presets":[""" + original + "]}");

            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync())!;
            Assert.Equal(4, body["expectedRevision"]!.GetValue<int>());
            Assert.True(body["later"]!.GetValue<bool>());
            Assert.Null(body["roles"]![0]!["subagentId"]);
            Assert.Null(body["roles"]![0]!["bindingRevision"]);
            Assert.Equal(1, body["roles"]![0]!["later"]!.GetValue<int>());
            Assert.Equal("value", body["tasks"]![0]!["later"]!.GetValue<string>());
            Assert.Equal("42", body["tasks"]![0]!["expectedResult"]!.GetValue<string>());
            Assert.Equal("summary", body["tasks"]![0]!["requiredFindings"]![0]!.GetValue<string>());
            Assert.Equal("supervised", body["strategy"]!.GetValue<string>());
            return Json(original);
        }));
        var model = new AgentTeamSettingsViewModel();
        await model.LoadAsync(new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh()), CancellationToken.None);
        model.Selected = model.Presets[1];
        model.EditPresetCommand.Execute(null);
        Assert.True(model.StrictRoles);
        Assert.Equal("docs", model.TemplateTasks[0].Rules.Resources);
        await model.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Team saved.", model.Notice);
    }

    [Fact]
    public async Task EditingScopedTemplateResolvesItsProjectWithoutLosingSelection()
    {
        using var http = new HttpClient(new Handler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/projects"
                ? Json("""[{"id":"p","name":"Data"},{"id":"q","name":"Other"}]""")
                : Json("""{"enabled":true,"coordinationVersion":1,"presets":[{"id":"team","revision":1,"projectId":"p","name":"Team","roles":[]}]}"""))));
        var model = new AgentTeamSettingsViewModel();
        await model.LoadAsync(new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh()), CancellationToken.None);
        model.Selected = model.Presets[1];
        model.EditPresetCommand.Execute(null);
        await model.LoadProjectsAsync(new(http, new Endpoint(), new Token(), new Refresh()), CancellationToken.None);
        Assert.Equal("Data", model.Project!.Name);
        Assert.Equal(3, model.Projects.Count);
        model.RestoreForChat(null, "q");
        Assert.Single(model.Presets);
        Assert.Equal("q", model.Projects[1].Id);
        model.RestoreForChat(null, "p");
        Assert.Equal("team", model.Presets[1].Id);
        model.RestoreForChat(null, null);
        Assert.Single(model.Presets);
        Assert.Single(model.Projects);
    }

    [Fact]
    public async Task CyclicTemplateAndDuplicateResourceKeysAreRejectedBeforeSending()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            return Task.FromResult(Json("""{"enabled":true,"coordinationVersion":1,"presets":[]}"""));
        }));
        var model = new AgentTeamSettingsViewModel();
        await model.LoadAsync(new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh()), CancellationToken.None);
        model.NewPresetCommand.Execute(null);
        model.Name = "Test";
        model.Roles[0].Name = "Writer";
        model.Objective = "Compare";
        foreach (var key in new[] { "a", "b" })
        {
            model.AddTemplateTaskCommand.Execute(null);
            var task = model.TemplateTasks[^1];
            task.Key = key;
            task.Instructions = "Verify";
            task.Acceptance = "Tested";
        }
        foreach (var item in model.TemplateTasks) item.Dependencies[0].Selected = true;
        await model.SaveCommand.ExecuteAsync(null);
        Assert.Contains("cycle", model.Notice);
        model.TemplateTasks[0].Rules.Resources = "docs, docs";
        await model.SaveCommand.ExecuteAsync(null);
        Assert.Contains("distinct keys", model.Notice);
    }

    [Fact]
    public async Task ReviewUsesOnlyArtifactsFromTheExactAttemptAndRetainsThreadContext()
    {
        var time = DateTimeOffset.UtcNow;
        var task = new TeamTask("verify", "test", "Run", "Prove", ["write"], 2, "review",
            [new(1, "w", "c", "completed", [], "Partial") { ResultTruncated = true, Acceptance = "Original", Requirements = new() { RequiredFindings = ["original_proof"] } }])
        {
            ExpectedResult = "42",
            RequiredFindings = ["summary", "named"],
            RequiredArtifacts = ["report"]
        };
        var board = new TeamBoard("parent", "Check", 3, "active", [new("test", "Tester")],
            [task, new("write", "test", "Write", "Proof", [], 2, "blocked", [new(1, "w", "old", "failed", [])]) { MaxAttempts = 1 }],
            0, [new("q", "write", "verify", "Check this", time) { Kind = "question" },
                new("a", "verify", "write", "Done", time) { Kind = "answer", ReplyTo = "q", AcknowledgedAt = time }])
        {
            StrictRoles = true,
            Artifacts = [new("report", 2, "New report", "New", [], "verify", "c", time),
                new("report", 1, "Older report", "Old", [], "verify", "old", time)]
        };
        TeamDecision? sent = null;
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/agent-teams")
                return Json("""{"enabled":true,"coordinationVersion":1,"presets":[]}""");
            if (request.Method == HttpMethod.Post)
                sent = JsonSerializer.Deserialize<TeamDecision>(await request.Content!.ReadAsStringAsync(), GaiaJson.Options);
            return Json(JsonSerializer.Serialize(board, GaiaJson.Options));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Test", "active", true)], []);
        await model.InitializeAsync("parent");
        Assert.Equal("test", Assert.Single(model.RoleOptions).Role?.Key);
        Assert.Contains("required", model.SummaryHeader);
        Assert.False(model.HasSharedFindings);
        var named = Assert.Single(model.AdditionalFindings);
        Assert.Equal("named", named.Key);
        named.Text = "Proof";
        Assert.Contains("Expected result · 42", model.Requirements);
        Assert.Equal("write", model.Graph[0].Nodes[0].Task.Key);
        Assert.Contains("Check this", model.Notes[1].Reply);
        Assert.Contains("Acknowledged", model.Notes[1].Delivery);
        Assert.Contains("Preview only", model.EvidenceSummary);
        Assert.Contains("Original", model.EvidenceSummary);
        Assert.Contains("original_proof", model.EvidenceSummary);
        Assert.Equal(2, model.Workspace.Count);
        Assert.True(model.NeedsReview);
        Assert.Equal(2, model.PendingReviews.Count);
        Assert.Equal("Old", model.Workspace.Single(item => item.Artifact.Version == 2).Prior?.Text);
        model.Reason = "Reviewed";
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.Null(sent);
        Assert.Contains("required findings", model.Notice);
        model.Finding = "OK";
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.Null(sent);
        Assert.Contains("required artifacts", model.Notice);
        var item = Assert.Single(model.SummaryFinding!.Artifacts);
        Assert.Contains("New report", item.Label);
        item.Include = true;
        await model.DecideCommand.ExecuteAsync("accept");
        Assert.Equal("report", Assert.Single(sent!.Findings!.First(item => item.Key == "summary").ArtifactKeys!));
        Assert.Equal("Proof", sent.Findings!.First(item => item.Key == "named").Text);
        model.SelectedTask = model.Tasks[1];
        Assert.False(model.CanRevise);
        Assert.Contains("Attempt limit reached", model.Requirements);
        board = board with
        {
            Revision = 4,
            Tasks = [task with { State = "accepted", Findings = sent.Findings }, board.Tasks[1]]
        };
        await model.RefreshAsync();
        Assert.True(model.HasSharedFindings);
        var entry = Assert.Single(model.SharedFindings, item => item.Label.Contains("named"));
        Assert.Equal("verify", entry.Task.Key);
        Assert.Equal("Proof", entry.Detail);
    }

    [Fact]
    public async Task PeerThreadsKeepBroadcastReceiptsAndReusedAssignmentsSeparate()
    {
        var time = DateTimeOffset.UnixEpoch;
        var broadcast = new TeamNote("a", "author", "first", new string('x', 4000), time, time)
            { Kind = "broadcast", SenderRunId = "source", RecipientRunId = "first-run" };
        var reply = new TeamNote("c", "first", "author", "Check", time, time)
            { Kind = "review", SenderRunId = "first-run", RecipientRunId = "source", ReplyTo = "a" };
        var board = new TeamBoard("parent", "Plan", 1, "active", [new("r", "Role")],
            [
                new("author", "r", "Write", "OK", [], 1, "assigned", [new(1, "w1", "source", "running", [])]),
                new("first", "r", "Review", "OK", [], 2, "assigned",
                    [new(1, "w2", "first-run", "completed", []), new(2, "w2", "reuse", "running", [])]),
                new("second", "r", "Review", "OK", [], 1, "assigned", [new(1, "w3", "second-run", "running", [])])
            ], 0,
            [
                broadcast,
                broadcast with { Id = "b", To = "second", RecipientRunId = "second-run", DeliveredAt = null },
                reply,
                reply with { Id = "d", SenderRunId = "reuse", Kind = "assistance" }
            ]);
        using var http = new HttpClient(new Handler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/agent-teams"
                ? Json("""{"enabled":true,"messaging":true,"coordinationVersion":1,"presets":[]}""")
                : Json(JsonSerializer.Serialize(board, GaiaJson.Options)))));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Test", "active", true)], []);
        await model.InitializeAsync("parent");
        var rows = model.Conversations;
        Assert.Equal(4, rows.Count);
        Assert.Equal(4000, rows[0].Text.Length);
        Assert.Equal("first-run", rows[0].Recipient?.ChildRunId);
        Assert.Equal("source", rows[0].Sender?.ChildRunId);
        Assert.Equal("reuse", rows[3].Sender?.ChildRunId);
        Assert.Contains("No acknowledgment", rows[0].Delivery);
        Assert.StartsWith("Review request", rows[1].Route);
        Assert.Contains("Attempt 1", rows[1].Route);
        Assert.True(rows[1].Reply.Length < 230);
        Assert.EndsWith("Pending retrieval", rows[2].Delivery);
        Assert.StartsWith("Assistance request", rows[3].Route);
        Assert.Equal("Earlier message unavailable", rows[3].Reply);
        model.FocusMessages = true;
        model.SelectedTask = model.Tasks[2];
        Assert.EndsWith("Pending retrieval", Assert.Single(model.Conversations).Delivery);
        board = board with { Notes = [broadcast with { AcknowledgedAt = time }] };
        await model.PollAsync(CancellationToken.None);
        Assert.True(model.NoNotes);
        model.FocusMessages = false;
        Assert.Contains("Acknowledged", Assert.Single(model.Conversations).Delivery);
    }

    [Fact]
    public async Task TaskRequirementsKeepSchemaOrderAndShowBothAssignmentWarnings()
    {
        var task = new TeamTask("edit", "writer", "Edit", "Verify", [], 2, "ready",
            [new(1, "worker", "child", "failed", [])])
        {
            MaxRequests = 3, MaxAttempts = 1,
            ResultSchema = new("object", new Dictionary<string, TeamResultProperty>
            {
                ["value"] = new("integer"), ["done"] = new("boolean")
            }, ["value"]),
            RequiredFindings = ["summary"], RequiredArtifacts = ["report"],
            ReadResources = ["notes"], Resources = ["file"], IndependentReview = true
        };
        var board = new TeamBoard("parent", "Review", 1, "active", [new("writer", "Writer")],
            [task, new("hold", "writer", "Hold", "OK", [], 1, "assigned", []) { Resources = ["file"] }], 0, []);
        using var http = new HttpClient(new Handler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/agent-teams"
                ? Json("""{"enabled":true,"coordinationVersion":1,"presets":[]}""")
                : Json(JsonSerializer.Serialize(board, GaiaJson.Options)))));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Test", "active", true)], []);
        Assert.Empty(model.Requirements);

        await model.InitializeAsync("parent");

        Assert.Equal(string.Join(Environment.NewLine,
            "Model request limit · 3",
            "Structured result · value (integer, required), done (boolean)",
            "Required findings · summary",
            "Required artifacts · report",
            "Read-only resources · notes",
            "Exclusive resources · file",
            "Requires a worker independent of the prerequisite tasks.",
            "1 of 1 attempts used",
            "Waiting for hold to release file.",
            "Attempt limit reached. This task cannot be reassigned."), model.Requirements);
        Assert.False(model.CanAssign);
    }

    [Fact]
    public async Task ReservedResourcesAndReusedWorkersExplainWhyAssignmentIsUnavailable()
    {
        var board = new TeamBoard("parent", "Review", 1, "active",
            [new("writer", "Writer"), new("reviewer", "Reviewer", SubagentId: "used")],
            [
                new("edit", "writer", "Edit", "OK", [], 1, "ready", []) { Resources = ["file"] },
                new("hold", "writer", "Hold", "OK", [], 1, "assigned", []) { Resources = ["file"] },
                new("write", "writer", "Write", "OK", [], 1, "accepted", [new(1, "used", "c", "completed", [])]),
                new("check", "reviewer", "Review", "OK", ["write"], 1, "ready", []) { IndependentReview = true }
            ], 0, []);
        using var http = new HttpClient(new Handler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/agent-teams"
                ? Json("""{"enabled":true,"coordinationVersion":1,"presets":[]}""")
                : Json(JsonSerializer.Serialize(board, GaiaJson.Options)))));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Test", "active", true)], []);
        await model.InitializeAsync("parent");
        Assert.False(model.CanAssign);
        Assert.Contains("Waiting for hold to release file", model.Requirements);
        model.SelectedTask = model.Tasks[3];
        Assert.False(model.CanAssign);
        Assert.Contains("already worked on write", model.Requirements);
    }

    [Fact]
    public void StructuredResultsAndModelBudgetRoundTripAndRejectAmbiguousRules()
    {
        var spec = new TeamTaskSpec("audit", "qa", "Count", "Review", [])
        {
            ResultSchema = new("object", new Dictionary<string, TeamResultProperty> { ["count"] = new("integer"), ["more"] = new("boolean") }, ["count"]),
            MaxRequests = 7
        };
        var rules = TeamTaskRules.From(spec);
        var edited = rules.Apply(spec, null);
        Assert.Equal(7, edited.MaxRequests);
        Assert.Equal("count", Assert.Single(edited.ResultSchema!.Required));
        Assert.Equal("boolean", edited.ResultSchema.Properties["more"].Type);
        rules.RequestLimit = "1001";
        Assert.Throws<FormatException>(() => rules.Apply(spec, null));
        rules.RequestLimit = "1";
        rules.ExpectedResult = "42";
        Assert.Throws<FormatException>(() => rules.Apply(spec, null));
        rules.ExpectedResult = "";
        rules.AddFieldCommand.Execute(null);
        var extra = rules.Fields[^1];
        extra.Name = "constructor";
        Assert.Throws<FormatException>(() => rules.Apply(spec, null));
        extra.Name = "count";
        Assert.Throws<FormatException>(() => rules.Apply(spec, null));
        rules.RemoveFieldCommand.Execute(extra);
        Assert.Equal(2, rules.Apply(spec, null).ResultSchema!.Properties.Count);
    }

    [Fact]
    public void ChangingTheRuleTypeRequiresClearingThePreviousChoice()
    {
        var rules = new TeamTaskRules { ExpectedResult = "42" };
        Assert.False(rules.CanUseSchema);
        Assert.False(rules.AddFieldCommand.CanExecute(null));
        rules.ExpectedResult = "";
        Assert.True(rules.AddFieldCommand.CanExecute(null));
        rules.AddFieldCommand.Execute(null);
        Assert.Equal("Structured result (1)", rules.SchemaLabel);
        Assert.False(rules.CanUseExactResult);
        rules.RemoveFieldCommand.Execute(Assert.Single(rules.Fields));
        Assert.True(rules.CanUseExactResult);
    }

    [Fact]
    public void WorkflowTeamRequiresTheCapabilityAndPinsTheChosenRevision()
    {
        var capabilities = new TeamCapabilities(true, false,
            [new("id", "Review", [], 7) { ProjectId = "project" }]);
        Assert.Empty(WorkflowTeamSelection.Options(capabilities, "project"));
        capabilities = capabilities with { CoordinationVersion = 1 };
        Assert.Single(WorkflowTeamSelection.Options(capabilities, "other"));
        var options = WorkflowTeamSelection.Options(capabilities, "project");
        var node = new JsonObject { ["kind"] = "agent" };
        options[1].Apply(node);
        Assert.Equal("id", node["teamId"]!.GetValue<string>());
        Assert.Equal(7, node["teamRevision"]!.GetValue<int>());
        options[0].Apply(node);
        Assert.False(node.ContainsKey("teamId"));
        Assert.False(node.ContainsKey("teamRevision"));
    }
}
