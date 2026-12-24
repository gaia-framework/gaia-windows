using System.Text.Json;
using System.Text.Json.Nodes;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Core;
using Gaia.Sdk.Subagents;
using GaiaDesktop.Services.Subagents;
using GaiaDesktop.Shared.ViewModels.Subagents;

namespace GaiaDesktop.Tests.Subagents;

public sealed partial class SubagentsClientTests
{
    [Fact]
    public async Task SavedTeamRoundTripsScopedKnowledgeAndOrderedCatalogFallbacks()
    {
        const string original = """
            {"id":"team","revision":4,"name":"Team","shareKnowledge":true,"projectId":"p",
             "roles":[{"name":"Writer","key":"write","fallbackModels":["cloud/a","cloud/b"]}],
             "objective":"Inspect","tasks":[{"role":"write","key":"check","instructions":"Review","acceptance":"OK",
                "dependsOn":[],"readResources":["source"],"resources":["report"]}]}
            """;
        JsonNode? sent = null;
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath == "/projects") return Json("""[{"id":"p","name":"Data"},{"id":"q","name":"Other"}]""");
            if (request.Method == HttpMethod.Get)
                return Json("""{"enabled":true,"coordinationVersion":2,"presets":[""" + original + "]}");
            sent = JsonNode.Parse(await request.Content!.ReadAsStringAsync());
            return Json(original);
        }));
        var vm = new AgentTeamSettingsViewModel();
        await vm.LoadAsync(new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh()), CancellationToken.None);
        vm.Selected = vm.Presets[1];
        vm.EditPresetCommand.Execute(null);
        Assert.True(vm.CanShareKnowledge);
        Assert.True(vm.ShareKnowledge);
        await vm.LoadProjectsAsync(new(http, new Endpoint(), new Token(), new Refresh()), CancellationToken.None);
        Assert.True(vm.ShareKnowledge);
        Assert.False(vm.EmptyLibrary);
        var card = Assert.Single(vm.SavedTeams);
        Assert.Contains("Data", card.Details);
        Assert.Contains("Revision 4", card.Details);
        Assert.Contains("Reuses findings", card.Details);
        Assert.Contains("Fallbacks configured", card.Details);
        Assert.False(Assert.Single(vm.TemplateTasks).Expanded);
        var role = Assert.Single(vm.Roles);
        Assert.True(role.SupportsFallbacks);
        role.LoadModels([]);
        Assert.Equal("cloud/a", role.FirstFallback?.Id);
        role.LoadModels([
            new ModelInfo { Id = "cloud/a", SupportsTools = true },
            new ModelInfo { Id = "cloud/b", SupportsTools = true },
            new ModelInfo { Id = "cloud/c", SupportsTools = true },
            new ModelInfo { Id = "bad id", SupportsTools = true },
            new ModelInfo { Id = "image", SupportsTools = false },
            new ModelInfo { Id = "unknown" }
        ]);
        Assert.Equal(4, role.FallbackChoices.Count);
        Assert.Equal("source", Assert.Single(vm.TemplateTasks).Rules.ReadResources);
        Assert.Empty(role.FallbackNotice);
        role.ThirdFallback = role.FirstFallback;
        Assert.Contains("different model", role.FallbackNotice);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Null(sent);
        Assert.Contains("distinct", vm.Notice);
        role.ThirdFallback = role.FallbackChoices[3];
        role.SecondFallback = TeamFallback.None;
        Assert.Contains("in order", role.FallbackNotice);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Null(sent);
        Assert.Contains("in order", vm.Notice);
        role.SecondFallback = role.FallbackChoices[2];
        Assert.Empty(role.FallbackNotice);
        Assert.Equal("Fallback models (3)", role.FallbackTitle);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(sent!["shareKnowledge"]!.GetValue<bool>());
        Assert.Equal("source", sent["tasks"]![0]!["readResources"]![0]!.GetValue<string>());
        Assert.Collection(sent["roles"]![0]!["fallbackModels"]!.Deserialize<string[]>()!,
            item => Assert.Equal("cloud/a", item),
            item => Assert.Equal("cloud/b", item),
            item => Assert.Equal("cloud/c", item));
        vm.EditPresetCommand.Execute(null);
        vm.Project = vm.Projects.Single(item => item.Id == "q");
        Assert.False(vm.ShareKnowledge);
        vm.ShareKnowledge = true;
        vm.Project = TeamProjectOption.Personal;
        Assert.False(vm.CanShareKnowledge);
        Assert.False(vm.ShareKnowledge);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Null(sent["projectId"]);
        Assert.Null(sent["shareKnowledge"]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task NewSettingsStayOffUnlessExplicitlyConfigured(int version)
    {
        JsonNode? sent = null;
        using var http = new HttpClient(new Handler(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return Json(JsonSerializer.Serialize(new TeamCapabilities(true, false, []) { CoordinationVersion = version }, GaiaJson.Options));
            sent = JsonNode.Parse(await request.Content!.ReadAsStringAsync());
            return Json("""{"id":"team","name":"Example","roles":[],"revision":1}""");
        }));
        var vm = new AgentTeamSettingsViewModel();
        await vm.LoadAsync(new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh()), CancellationToken.None);
        vm.NewPresetCommand.Execute(null);
        vm.Name = "Example";
        vm.Roles[0].Name = "Reviewer";
        Assert.Equal(version == 2, vm.Roles[0].SupportsFallbacks);
        Assert.False(vm.CanShareKnowledge);
        vm.AddTemplateTaskCommand.Execute(null);
        var task = Assert.Single(vm.TemplateTasks);
        task.Key = "audit";
        task.Acceptance = "Evidence";
        task.Instructions = "Review";
        vm.Objective = "Audit";
        Assert.Equal(version == 2, task.Rules.SupportsSharedReads);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(sent);
        Assert.Null(sent["shareKnowledge"]);
        Assert.Null(sent["roles"]![0]!["fallbackModels"]);
        Assert.Null(sent["tasks"]![0]!["readResources"]);
    }

    [Fact]
    public void SharedReadKeysCannotOverlapExclusiveClaimsOrExceedEight()
    {
        var spec = new TeamTaskSpec("review", "auditor", "Read", "Correct", []) { Resources = ["file"] };
        var rules = TeamTaskRules.From(spec, sharedReads: true);
        rules.ReadResources = "file";
        Assert.Throws<FormatException>(() => rules.Apply(spec, null));
        rules.ReadResources = "a,b,c,d,e,f,g,h,i";
        Assert.Throws<FormatException>(() => rules.Apply(spec, null));
        rules.ReadResources = "notes, sheet";
        var updated = rules.Apply(spec, null);
        Assert.Collection(updated.ReadResources!, item => Assert.Equal("notes", item), item => Assert.Equal("sheet", item));
        Assert.Equal("file", Assert.Single(updated.Resources!));
    }

    [Fact]
    public async Task BoardSharesReadsAcrossTasksAndKeepsKnowledgeSeparateFromCurrentEvidence()
    {
        var board = new TeamBoard("parent", "Review", 1, "active", [new("role", "Role")],
            [
                new("edit", "role", "Edit", "OK", [], 1, "ready", []) { Resources = ["file"] },
                new("read", "role", "Read", "OK", [], 1, "ready", []) { ReadResources = ["file"] },
                new("hold", "role", "Hold", "OK", [], 1, "assigned",
                    [new(1, "worker", "child", "running", []) { Model = "cloud/primary", Requirements = new() { ReadResources = ["file"] } }])
                    { ReadResources = ["file"] }
            ], 0, [])
        {
            CoordinationVersion = 2,
            Knowledge = [new("previous", "test", "evidence", "Approved", [new("report", 3, "Results", "OK")])]
        };
        using var http = new HttpClient(new Handler(request => Task.FromResult(
            request.RequestUri!.AbsolutePath == "/agent-teams"
                ? Json("""{"enabled":true,"coordinationVersion":2,"presets":[]}""")
                : Json(JsonSerializer.Serialize(board, GaiaJson.Options)))));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Test", "active", true)], []);
        await model.InitializeAsync("parent");
        Assert.True(model.HasKnowledge);
        Assert.Equal("previous", Assert.Single(model.Knowledge).Finding.RootRunId);
        Assert.Equal(3, Assert.Single(model.Knowledge[0].Finding.Artifacts).Version);
        Assert.Empty(model.Workspace);
        Assert.Empty(model.Evidence);
        Assert.False(model.CanAssign);
        Assert.Contains("Waiting for hold to release file", model.Requirements);
        Assert.Single(model.TaskGroups);
        model.GroupByStatus = true;
        Assert.Equal(2, model.TaskGroups.Count);
        Assert.Contains("Waiting for hold", model.TaskGroups[0].Nodes[0].Detail);
        Assert.Empty(model.SharedFindings);
        model.SelectedTask = model.Tasks[1];
        Assert.True(model.CanAssign);
        model.EditTaskCommand.Execute(null);
        Assert.Equal("file", model.Rules.ReadResources);
        Assert.True(model.Rules.SupportsSharedReads);
        model.SelectedTask = model.Tasks[2];
        Assert.Contains("cloud/primary", model.EvidenceSummary);
        var holder = board.Tasks[2];
        var attempt = holder.Attempts[0] with { Model = "cloud/next", FallbackReason = "provider_unavailable" };
        board = board with { Tasks = [board.Tasks[0], board.Tasks[1], holder with { Attempts = [attempt] }] };
        await model.RefreshAsync();
        Assert.Contains("cloud/next", model.EvidenceSummary);
        Assert.Contains("Fallback · Provider unavailable", model.EvidenceSummary);
        Assert.Contains("read-only resources", model.EvidenceSummary);
        board = board with { Revision = 2, Tasks = [board.Tasks[0], board.Tasks[1], holder with { ReadResources = null, Resources = ["file"] }] };
        await model.RefreshAsync();
        model.SelectedTask = model.Tasks[1];
        Assert.False(model.CanAssign);
        Assert.Contains("Waiting for hold", model.Requirements);
    }

    [Theory]
    [InlineData("team_resource_lost", "reservation expired")]
    [InlineData("team_resource_busy", "Another task")]
    public async Task ExternalLeaseConflictExplainsWhyWorkDidNotStartAndNeverRetries(string code, string text)
    {
        var board = new TeamBoard("parent", "Review", 1, "active", [new("role", "Role")],
            [new("write", "role", "Write", "OK", [], 1, "ready", []) { Resources = ["file"] }], 0, []);
        int attempts = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                attempts++;
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Conflict)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { code }))
                });
            }
            return Task.FromResult(request.RequestUri!.AbsolutePath == "/agent-teams"
                ? Json("""{"enabled":true,"coordinationVersion":2,"presets":[]}""")
                : Json(JsonSerializer.Serialize(board, GaiaJson.Options)));
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        var workers = new SubagentsService(CreateClient(_ => throw new InvalidOperationException()), null!, null!);
        using var model = new AgentTeamBoardViewModel(teams, workers, [new("parent", "Test", "active", true)], []);
        await model.InitializeAsync("parent");
        Assert.False(model.Rules.SupportsSharedReads);
        await model.AssignCommand.ExecuteAsync(null);
        Assert.Contains(text, model.Notice);
        Assert.Empty(model.RetryLabel);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RemovingItemsDoesNotSilentlyChangeTheTemplateGraph()
    {
        using var http = new HttpClient(new Handler(request => Task.FromResult(
            Json("""{"enabled":true,"coordinationVersion":2,"presets":[]}"""))));
        var vm = new AgentTeamSettingsViewModel();
        await vm.LoadAsync(new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh()), CancellationToken.None);
        Assert.True(vm.EmptyLibrary);
        vm.NewPresetCommand.Execute(null);
        vm.AddTemplateTaskCommand.Execute(null);
        var source = Assert.Single(vm.TemplateTasks);
        Assert.True(source.Expanded);
        source.Key = "source";
        vm.AddTemplateTaskCommand.Execute(null);
        var dependent = vm.TemplateTasks[1];
        dependent.Key = "review";
        var link = Assert.Single(dependent.Dependencies);
        link.Selected = true;
        vm.RemoveTemplateTaskCommand.Execute(source);
        Assert.Contains("review", vm.Notice);
        Assert.Equal(2, vm.TemplateTasks.Count);
        vm.RemoveRoleCommand.Execute(vm.Roles[0]);
        Assert.Single(vm.Roles);
        Assert.Contains("source", vm.Notice);
        link.Selected = false;
        vm.RemoveTemplateTaskCommand.Execute(source);
        Assert.Same(dependent, Assert.Single(vm.TemplateTasks));
        Assert.Empty(vm.Notice);
    }

    [Fact]
    public async Task OwnerFallbackPolicyIsNeverInjectedByBoardMutations()
    {
        var role = new TeamRole("writer", "Writer") { FallbackModels = ["cloud/next"] };
        using var http = new HttpClient(new Handler(async request =>
        {
            var command = JsonNode.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Null(command!["roles"]![0]!["fallbackModels"]);
            return Json("""{"rootRunId":"root","objective":"Test","status":"active","tasks":[],"roles":[],"notes":[]}""");
        }));
        var teams = new AgentTeamsClient(http, new Endpoint(), new Token(), new Refresh());
        await teams.PlanAsync("root", new("Test", [role], []), "create");
        await teams.EditAsync("root", new(1, [role]), "edit");
    }
}
