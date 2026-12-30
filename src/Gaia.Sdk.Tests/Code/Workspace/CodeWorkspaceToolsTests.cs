using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    private static readonly CodeSession Managed = new("abc", "Test", "Demo", "main", "Managed", "qa", "review",
        2, DateTimeOffset.UnixEpoch, TargetId: "guest", Review: new("r2", "", false, [], Base: "r1"))
    { Checkpoints = ["r1", "checkpoint", "r2"] };
    private static readonly CodeExtension Extension = new("web", "guest", "Preview", "image", "preview", "rev");
    private static readonly CodeCapabilities Workspace = new(true, 1, true, true,
        [new("guest", "Guest", "main", "Managed", Interactive: true)], Interactive: true)
    { Ranges = true, MergePreview = true, Extensions = [Extension] };
    private static readonly CodeFile File = new("src/a b.ts", "ours", "blob");
    private static readonly CodeMergePreview Preview = new(File.Path, File.Revision, "base", "ours", "incoming", "combined", 0, "tip");

    [Theory]
    [InlineData("browser", "index.html", "src/App.tsx")]
    [InlineData("dotnet", "App.csproj", "src/Program.cs")]
    public void LaunchSupportsAnIndependentInitialBreakpointFile(string runtime, string path, string file)
    {
        var shell = new CodeShell("leased", "revision", 2, "")
        {
            Dap = true,
            Adapters = [new(runtime, runtime, [Path.GetExtension(path)], [], ["run"])]
        };
        var request = new CodeDebugRequest("start", runtime, path, [10]) { Mode = "run", BreakpointPath = file };
        var json = JsonSerializer.SerializeToElement(request.ForShell(shell), GaiaJson.Options);
        Assert.Equal(path, json.GetProperty("path").GetString());
        Assert.Equal(file, json.GetProperty("breakpointPath").GetString());
        Assert.Throws<ArgumentException>(() => (request with { BreakpointPath = "../Other.cs" }).ForShell(shell));
        Assert.Throws<ArgumentException>(() => (request with { Lines = [] }).ForShell(shell));
    }

    [Theory]
    [InlineData("count", true)]
    [InlineData("screen.view.width", true)]
    [InlineData("alert()", false)]
    [InlineData("a.b.c.d.e.f.g", false)]
    [InlineData("a = 1", false)]
    public void WatchesAcceptOnlyBoundedVariablePaths(string input, bool expected)
        => Assert.Equal(expected, CodeDebugRequest.ValidWatch(input));

    [Theory]
    [InlineData("", true)]
    [InlineData("gap > 4", true)]
    [InlineData("ready == True", true)]
    [InlineData("count < -1.3", true)]
    [InlineData("value == \"test 2\"", true)]
    [InlineData("run()", false)]
    [InlineData("a == 4\n", false)]
    [InlineData("a = 1", false)]
    public void ConditionsMatchTheAdapterComparisonGrammar(string input, bool expected)
        => Assert.Equal(expected, CodeDebugRequest.ValidCondition(input));

    [Fact]
    public async Task DebuggingConsentIsPerTurnAndCannotBeQueued()
    {
        var reply = JsonSerializer.Serialize(Managed with
        {
            DebugEvidence = [new("Before", "r2", "base64")]
        }, GaiaJson.Options);

        using var peer = new Peer(HttpStatusCode.OK, reply);
        peer.More.Enqueue(reply);
        peer.More.Enqueue(reply);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };

        var created = await client.CreateTurnAsync(Guid.NewGuid(), "guest", "Inspect", null, true);
        Assert.Equal("Before", Assert.Single(created.DebugEvidence!).Label);
        await client.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Continue", new CodeTurnOptions("qa", AllowDebug: true));
        await client.ContinueAsync("abc", Guid.NewGuid(), 2, "Review only");
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Queue", new CodeTurnOptions(AllowDebug: true), "attempt"));

        Assert.Equal(3, peer.Requests.Count);
        using var start = JsonDocument.Parse(peer.Requests[0].Body);
        using var turn = JsonDocument.Parse(peer.Requests[1].Body);
        using var next = JsonDocument.Parse(peer.Requests[2].Body);
        Assert.True(start.RootElement.GetProperty("allowDebug").GetBoolean());
        Assert.True(turn.RootElement.GetProperty("allowDebug").GetBoolean());
        Assert.False(next.RootElement.TryGetProperty("allowDebug", out _));
    }

    [Fact]
    public void LocalDebugDoesNotImplyShellOrGitAccess()
    {
        var local = Workspace.Targets![0] with { Local = true, Shell = true, AgentDebug = true };
        var caps = Workspace with { Targets = [local], Rebase = true };

        Assert.True(caps.CanUseLocalDebugger(Managed));
        Assert.False(caps.CanUseTerminal(Managed));
        Assert.False(caps.CanRebase(Committed));
        Assert.Empty(caps.AvailableExtensions(Managed));
        Assert.False((caps with { Targets = [local with { Shell = false }] }).CanUseLocalDebugger(Managed));
    }

    [Fact]
    public async Task WorkspaceToolsPreserveRangeOrderAndExactGrants()
    {
        using var peer = new Peer(HttpStatusCode.OK, JsonSerializer.Serialize(Managed.Review, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(Preview, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(Managed with { Version = 3 }, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(new CodeCommandResult("capture", 0, Managed), GaiaJson.Options));
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var caps = JsonSerializer.Deserialize<CodeCapabilities>(JsonSerializer.Serialize(Workspace, GaiaJson.Options), GaiaJson.Options)!;
        Assert.Equal(["r1", "checkpoint", "r2"], Managed.GetSavedRevisions());
        Assert.Equal("r2", (await client.RangeAsync(caps, Managed, "r1", "r2")).Revision);
        var preview = await client.PreviewMergeAsync(caps, Managed, File);
        Assert.Equal(Preview, preview);
        Assert.Equal(3, (await client.SaveMergeAsync(caps, Managed, Guid.NewGuid(), preview, "edited")).Version);
        Assert.Equal("capture", (await client.RunExtensionAsync(caps, Managed, Guid.NewGuid(), Extension)).Output);
        Assert.EndsWith("/abc/diff?scope=range&from=r1&to=r2", peer.Requests[0].Path);
        Assert.EndsWith("/abc/file?path=src%2Fa%20b.ts&merge=target", peer.Requests[1].Path);
        using var save = JsonDocument.Parse(peer.Requests[2].Body);
        Assert.Equal("tip", save.RootElement.GetProperty("mergeRevision").GetString());
        Assert.Equal("blob", save.RootElement.GetProperty("revision").GetString());
        Assert.Equal("edited", save.RootElement.GetProperty("content").GetString());
        using var extension = JsonDocument.Parse(peer.Requests[3].Body);
        Assert.Equal("web", extension.RootElement.GetProperty("extensionId").GetString());
        Assert.Equal("rev", extension.RootElement.GetProperty("extensionRevision").GetString());
        Assert.Equal("preview", extension.RootElement.GetProperty("command").GetString());
        Assert.False(extension.RootElement.TryGetProperty("image", out _));
    }

    [Fact]
    public async Task WorkspaceToolsRejectIneligibleInputsBeforeSending()
    {
        using var peer = new Peer(HttpStatusCode.OK, "{}");
        using var http = new HttpClient(peer);
        var assistant = new CodeSessionsClient(http, peer, peer, peer);
        var paired = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var local = Workspace with { Targets = [Workspace.Targets![0] with { Local = true }] };
        await Assert.ThrowsAsync<InvalidOperationException>(() => assistant.RangeAsync(Workspace, Managed, "r1", "r2"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => paired.PreviewMergeAsync(local, Managed, File));
        await Assert.ThrowsAsync<ArgumentException>(() => paired.PreviewMergeAsync(Workspace, Managed, File with { Path = "../x" }));
        await Assert.ThrowsAsync<ArgumentException>(() => paired.RangeAsync(Workspace, Managed, "r1", "r1"));
        await Assert.ThrowsAsync<ArgumentException>(() => paired.RangeAsync(Workspace, Managed, "other", "r2"));
        await Assert.ThrowsAsync<ArgumentException>(() => paired.RunExtensionAsync(Workspace, Managed, Guid.NewGuid(), Extension with { Command = "changed" }));
        await Assert.ThrowsAsync<ArgumentException>(() => paired.SaveMergeAsync(Workspace, Managed, Guid.NewGuid(), Preview with { MergeRevision = "" }, "edited"));
        Assert.Empty(local.AvailableExtensions(Managed));
        var routine = new CodeRoutine("sync", "Sync", "guest", "qa", "review", "check", "rev") { RequiresPassing = "gate" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => paired.RunRoutineAsync(routine, Guid.NewGuid()));
        Assert.True((routine with { PrerequisiteMet = true }).CanRunNow);
        Assert.Empty(peer.Requests);
    }

    [Fact]
    public async Task RejectsStalePreviewAndMismatchedRange()
    {
        using var peer = new Peer(HttpStatusCode.OK, JsonSerializer.Serialize(Preview with { Ours = "changed" }, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(Managed.Review, GaiaJson.Options));
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        await Assert.ThrowsAsync<JsonException>(() => client.PreviewMergeAsync(Workspace, Managed, File));
        await Assert.ThrowsAsync<JsonException>(() => client.RangeAsync(Workspace, Managed, "r2", "r1"));
    }

    private static readonly CodeSession Committed = Managed with
    {
        Branch = "gaia/abc",
        CommitRevision = "r2",
        CommitSha = "head"
    };
    private static readonly CodeCapabilities RebaseAccess = Workspace with { Rebase = true };

    private static readonly CodeRebasePreview Conflict = new("head", "r1", "tip", 2, false,
        [new("file", "text", ["main.ts"])]);

    private static readonly CodeRebasePreview Ready = Conflict with { Ready = true, Conflicts = [] };

    [Fact]
    public async Task RebaseUsesThePreviewedCommitAndExplicitApplyOnlyAfterResolution()
    {
        using var peer = new Peer(HttpStatusCode.OK, JsonSerializer.Serialize(Conflict, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(Ready, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(Committed with { Version = 3 }, GaiaJson.Options));
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };

        var draft = await api.PreviewRebaseAsync(RebaseAccess, Committed);
        CodeRebaseChoice[] choices = [new("file", "task")];
        var resolved = await api.ResolveRebaseAsync(RebaseAccess, Committed, Guid.NewGuid(), draft, choices);
        var saved = await api.ApplyRebaseAsync(RebaseAccess, Committed, Guid.NewGuid(), resolved, choices);

        Assert.Equal(3, saved.Version);
        Assert.All(peer.Requests, request => Assert.EndsWith("/sessions/abc/rebase", request.Path));
        for (var i = 1; i <= 2; i++)
        {
            using var document = JsonDocument.Parse(peer.Requests[i].Body);
            var body = document.RootElement;
            Assert.Equal(i == 2, body.GetProperty("apply").GetBoolean());
            Assert.Equal("head", body.GetProperty("head").GetString());
            Assert.Equal("tip", body.GetProperty("target").GetString());
            Assert.Equal("r1", body.GetProperty("base").GetString());
            Assert.Equal("r2", body.GetProperty("revision").GetString());
            Assert.Equal("task", body.GetProperty("choices")[0].GetProperty("side").GetString());
            Assert.Equal(2, body.GetProperty("version").GetInt64());
        }
    }

    [Fact]
    public async Task RebaseRejectsStaleSourcesPublishedBranchesAndPrematureApplication()
    {
        using var peer = new Peer(HttpStatusCode.OK,
            JsonSerializer.Serialize(Ready with { Target = "other" }, GaiaJson.Options));
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var key = Guid.NewGuid();

        Assert.False(RebaseAccess.CanRebase(Committed with { Pushed = "head" }));
        Assert.False(RebaseAccess.CanRebase(Committed with { Branch = "main" }));
        var named = RebaseAccess with { CustomBranches = true };
        Assert.True(named.CanRebase(Committed with { Branch = "feature/calendar" }));
        Assert.False(named.CanRebase(Committed with { Branch = "main" }));
        Assert.False(RebaseAccess.CanRebase(Committed with { Branch = "feature/calendar" }));
        Assert.False(named.CanRebase(Committed with { Branch = "feature/calendar", Pushed = "head" }));
        Assert.False(RebaseAccess.CanRebase(Committed with { CommitRevision = "stale" }));
        Assert.False(Workspace.CanRebase(Committed));
        await Assert.ThrowsAsync<InvalidOperationException>(() => api.PreviewRebaseAsync(RebaseAccess, Managed));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ApplyRebaseAsync(RebaseAccess, Committed, key, Conflict, []));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ApplyRebaseAsync(
            RebaseAccess, Committed, key, Ready with { Target = Ready.Base }, []));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ResolveRebaseAsync(RebaseAccess, Committed, key, Conflict, []));
        Assert.Empty(peer.Requests);
        await Assert.ThrowsAsync<JsonException>(() => api.ResolveRebaseAsync(RebaseAccess, Committed, key, Conflict,
            [new("file", "target")]));
    }

    [Fact]
    public void DebuggerRequiresAdvertisedLeaseAndSendsOnlyStructuredFields()
    {
        var legacy = new CodeShell("lease", "r", 7, "terminal output");
        var shell = legacy with { Dap = true };
        var request = new CodeDebugRequest("start", "python", "debug.py", [3]);

        Assert.Throws<ArgumentException>(() => request.ForShell(legacy));
        using var start = JsonDocument.Parse(JsonSerializer.Serialize(request.ForShell(shell), GaiaJson.Options));
        var body = start.RootElement;
        Assert.Equal("debug", body.GetProperty("op").GetString());
        Assert.Equal(7, body.GetProperty("sequence").GetInt64());
        Assert.Equal("debug.py", body.GetProperty("path").GetString());
        Assert.Equal(3, body.GetProperty("lines")[0].GetInt32());
        Assert.False(body.TryGetProperty("line", out _));

        foreach (var action in new[] { "stepIn", "stepOut", "next", "continue", "pause", "stop" })
        {
            var operation = new CodeDebugRequest(action).ForShell(shell);
            using var next = JsonDocument.Parse(JsonSerializer.Serialize(operation, GaiaJson.Options));
            Assert.Equal(4, next.RootElement.EnumerateObject().Count());
            Assert.Equal(action, next.RootElement.GetProperty("action").GetString());
        }

        Assert.Throws<ArgumentException>(() => new CodeDebugRequest("line").ForShell(shell));
        Assert.Throws<ArgumentException>(() => new CodeDebugRequest("breakpoints", Lines: [0]).ForShell(shell));
        Assert.Throws<ArgumentException>(() => new CodeDebugRequest("start", "node", "../main.js", []).ForShell(shell));
        Assert.False(CodeDebugRequest.ValidLines(Enumerable.Range(1, 65).ToArray()));
    }

    [Fact]
    public void DebuggerOnlyLaunchesProfilesFromTheCurrentShell()
    {
        var shell = new CodeShell("lease", "r", 1, "") { Dap = true };
        var request = new CodeDebugRequest("start", "custom", "src/example.ts", []) { Mode = "test" };
        Assert.Throws<ArgumentException>(() => request.ForShell(shell));
        Assert.Empty((shell with { Adapters = [] }).AvailableAdapters);

        var adapter = new CodeDebugAdapter("custom", "TypeScript", [".ts"], ["tests"], ["run", "test"]);
        shell = shell with { Adapters = [adapter] };
        var start = JsonSerializer.SerializeToElement(request.ForShell(shell), GaiaJson.Options);

        Assert.Equal("test", start.GetProperty("mode").GetString());
        Assert.Throws<ArgumentException>(() => (request with { Mode = "exec" }).ForShell(shell));
        Assert.Throws<ArgumentException>(() => (request with { Path = "src/example.py" }).ForShell(shell));
        Assert.Throws<ArgumentException>(() => (request with { Path = "../example.ts" }).ForShell(shell));
        Assert.Throws<ArgumentException>(() => new CodeDebugRequest("capture").ForShell(shell));
    }

    [Fact]
    public void AdvancedDebuggerRequestsAreBoundedAndSequenceBound()
    {
        var shell = new CodeShell("lease", "r", 2, "")
        {
            Dap = true,
            Adapters = [new("browser", "Browser", [".html"], ["conditional", "browser", "threads",
                "watches", "variables", "exceptions"], ["run"])],
            Debug = new("paused", "browser", "example.html", "", [], [], [])
        };
        var click = new CodeDebugRequest("click") { X = 1279, Y = 719 };
        var points = new CodeDebugRequest("breakpoints", Path: "src/index.ts", Lines: [4]) { Conditions = ["x > 42"] };
        CodeDebugRequest[] actions = [
            click, points, new("thread") { ThreadId = 2 }, new("frame") { FrameId = 0 },
            new("expand") { Reference = 1 }, new("watch") { Expression = "person.name" },
            new("exceptions") { Enabled = true }, new("capture"), new("restart")
        ];
        foreach (var action in actions)
        {
            var body = JsonSerializer.SerializeToElement(action.ForShell(shell), GaiaJson.Options);
            Assert.Equal("lease", body.GetProperty("id").GetString());
            Assert.Equal(2, body.GetProperty("sequence").GetInt32());
            Assert.Equal(action.Action, body.GetProperty("action").GetString());
        }

        Assert.Throws<ArgumentException>(() => (click with { X = 1280 }).ForShell(shell));
        Assert.Throws<ArgumentException>(() => (points with { Conditions = [] }).ForShell(shell));
        Assert.Throws<ArgumentException>(() => (points with { Path = ".env" }).ForShell(shell));
    }
}
