using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Net;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    private const string Review = """
        {"id":"abc","title":"Fix time","repository":"Calendar","branch":"develop","host":"Local Docker",
        "model":"qa","state":"review","version":2,"updatedAt":"2026-12-23T12:00:00Z",
        "review":{"revision":"r2","diff":"-a\n+b","truncated":true,"checks":[{"name":"Timezone","status":"passed","output":"1 passed"}]}}
        """;

    [Theory]
    [InlineData(404, "missing")]
    [InlineData(403, "denied")]
    [InlineData(200, "{}")]
    [InlineData(200, "<html>")]
    [InlineData(200, """{"enabled":true,"version":2,"canReview":true}""")]
    [InlineData(200, """{"enabled":false,"version":1,"canReview":true}""")]
    public async Task DiscoveryFailsClosed(int status, string body)
    {
        using var peer = new Peer((HttpStatusCode)status, body);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);

        Assert.Null(await client.DiscoverAsync());
        Assert.Equal("/api/v1/code/capabilities", Assert.Single(peer.Requests).Path);
    }

    [Fact]
    public async Task LinkedChecksUseProjectVersionAndServerIssuedIdsOnlyWhenPaired()
    {
        var first = new CodeLinkedCheck("a", 7, "r7", Guid.NewGuid());
        var second = new CodeLinkedCheck("b", 9, "r9", Guid.NewGuid());
        var saved = new CodeProjects([], [], 3) { LinkedChecks = [first, second] };
        using var peer = new Peer(HttpStatusCode.OK, JsonSerializer.Serialize(saved, GaiaJson.Options));
        peer.More.Enqueue(JsonSerializer.Serialize(new CodeProjects([], [], 4), GaiaJson.Options));
        using var http = new HttpClient(peer);
        var assistant = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<InvalidOperationException>(() => assistant.LinkChecksAsync(2, "a", "b"));
        var paired = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        await Assert.ThrowsAsync<ArgumentException>(() => paired.LinkChecksAsync(2, "a", "a"));
        Assert.Empty(peer.Requests);
        var result = await paired.LinkChecksAsync(2, "a", "b");
        Assert.Equal(saved.LinkedChecks, result.LinkedChecks);
        Assert.Null((await paired.UnlinkChecksAsync(result.Version)).LinkedChecks);
        Assert.All(peer.Requests, request => Assert.Equal("/api/v1/code/projects", request.Path));
        using var link = JsonDocument.Parse(peer.Requests[0].Body);
        Assert.Equal("linkChecks", link.RootElement.GetProperty("action").GetString());
        Assert.Equal(2, link.RootElement.GetProperty("version").GetInt64());
        Assert.Equal(["a", "b"], link.RootElement.GetProperty("sessionIds").Deserialize<string[]>()!);
        Assert.Equal(3, link.RootElement.EnumerateObject().Count());
        using var unlink = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal("unlinkChecks", unlink.RootElement.GetProperty("action").GetString());
        Assert.Equal(3, unlink.RootElement.GetProperty("version").GetInt64());
        Assert.Equal(2, unlink.RootElement.EnumerateObject().Count());
    }

    [Fact]
    public void InvalidSavedCheckPairsAreRejected()
    {
        var a = new CodeLinkedCheck("a", 1, "r", Guid.NewGuid());
        var b = new CodeLinkedCheck("b", 2, "s", Guid.NewGuid());
        var org = new CodeProjects([], [], 1);
        CodeLinkedCheck[][] invalid = [[], [a], [a, a], [a, b with { RequestId = a.RequestId }],
            [a, b with { RequestId = Guid.Empty }], [a, b with { Revision = "" }], [a, b with { Version = 0 }]];
        foreach (var pair in invalid)
            Assert.Throws<JsonException>(() => CodeProjects.Validate(org with { LinkedChecks = pair }));
    }

    [Fact]
    public async Task PreservesOptionalRoutineIdentityWithoutChangingOrdinarySessions()
    {
        var body = Review.Replace("\"version\":2", """
            "version":2,"routine":{"id":"daily","name":"Daily","kind":"checks","revision":"r1"}
            """, StringComparison.Ordinal);
        using var peer = new Peer(HttpStatusCode.OK, body);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var session = await client.GetAsync("abc");

        Assert.Equal(new CodeRoutineReference("daily", "Daily", "checks", "r1"), session.Routine);
        Assert.Null(JsonSerializer.Deserialize<CodeSession>(Review, GaiaJson.Options)!.Routine);
    }

    [Fact]
    public async Task SendsTypedOperationsAndRetainsIdempotencyOnRetry()
    {
        using var peer = new Peer(HttpStatusCode.Accepted, Review);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var key = Guid.NewGuid();
        var session = await client.CreateAsync(key, "calendar", "Fix time");
        var review = Assert.IsType<CodeReview>(session.Review);
        Assert.True(review.Truncated);
        Assert.Equal("passed", Assert.Single(review.Checks!).Status);
        await client.CreateAsync(key, "calendar", "Fix time");
        await client.ContinueAsync("abc", Guid.NewGuid(), 2, "Rerun");
        await client.StopAsync("abc", Guid.NewGuid(), 3);
        Assert.Equal(peer.Requests[0], peer.Requests[1]);
        Assert.Equal("/api/v1/code/sessions", peer.Requests[0].Path);
        Assert.Equal("/api/v1/code/sessions/abc/turns", peer.Requests[2].Path);
        Assert.Equal("/api/v1/code/sessions/abc/stop", peer.Requests[3].Path);
        using var stop = JsonDocument.Parse(peer.Requests[3].Body);
        Assert.Equal(3, stop.RootElement.GetProperty("version").GetInt32());
        Assert.False(stop.RootElement.TryGetProperty("prompt", out _));
        Assert.False(stop.RootElement.TryGetProperty("attempt", out _));
    }

    [Fact]
    public async Task StopSuppliesTheObservedAttemptWithoutDiscardingTheVersion()
    {
        using var peer = new Peer(HttpStatusCode.Accepted,
            """{"id":"abc","version":12,"state":"stopping","attempt":"run-one"}""");
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var key = Guid.NewGuid();

        var receipt = await client.StopAttemptAsync("abc", key, 10, "run-one");

        Assert.Equal("stopping", receipt.State);
        Assert.Equal("run-one", receipt.Attempt);
        await Assert.ThrowsAsync<ArgumentException>(() => client.StopAttemptAsync("abc", key, 10, " "));
        var request = Assert.Single(peer.Requests);
        Assert.Equal("/api/v1/code/sessions/abc/stop", request.Path);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("run-one", body.RootElement.GetProperty("attempt").GetString());
        Assert.Equal(10, body.RootElement.GetProperty("version").GetInt64());
        Assert.Equal(key, body.RootElement.GetProperty("requestId").GetGuid());
    }

    [Fact]
    public async Task FencesAccountChangesAndInvalidRoutes()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review) { SwitchAccount = true };
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync("abc"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAsync(".."));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAsync("name/x"));
        Assert.Single(peer.Requests);
    }

    [Fact]
    public async Task PaginatesAndKeepsTheHighestVersionAcrossOverlappingPages()
    {
        var session = new CodeSession("a", "Test", "Repo", "main", "local", "m", "review", 2, DateTimeOffset.UtcNow);
        string first = JsonSerializer.Serialize(new CodeSessionList([session], "a+b&c/?=#"), GaiaJson.Options);
        string second = JsonSerializer.Serialize(new CodeSessionList([session with { Version = 1 },
            session with { Id = "b" }, session with { Id = "b", Version = 3 }]), GaiaJson.Options);
        using var peer = new Peer(HttpStatusCode.OK, first) { More = new Queue<string>([second]) };
        using var http = new HttpClient(peer);
        var list = await new CodeSessionsClient(http, peer, peer, peer).ListAsync();
        Assert.Equal(["a", "b"], list.Select(item => item.Id));
        Assert.Equal([2L, 3L], list.Select(item => item.Version));
        Assert.Equal("/api/v1/code/sessions?cursor=a%2Bb%26c%2F%3F%3D%23", peer.Requests[1].Path);
    }

    [Fact]
    public async Task StopsOnCursorCycle()
    {
        using var peer = new Peer(HttpStatusCode.OK, """{"sessions":[],"next":"repeat"}""");
        using var http = new HttpClient(peer);
        await Assert.ThrowsAsync<JsonException>(() => new CodeSessionsClient(http, peer, peer, peer).ListAsync());
        Assert.Equal(2, peer.Requests.Count);
    }

    [Fact]
    public async Task FileListingKeepsLegacyPathAndEscapesOpaqueCursors()
    {
        using var peer = new Peer(HttpStatusCode.OK, """{"files":["a/b.txt"],"next":"a+b/c=&%"}""");
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        await CodeConnection.ReadTreeAsync(api, "abc", null, null, null);
        var page = await CodeConnection.ReadTreeAsync(api, "abc", "", "", 250);
        await CodeConnection.ReadTreeAsync(api, "abc", "docs/3 & #", "alpha+/=&%", 500);
        Assert.Equal("a+b/c=&%", page.Next);
        Assert.Equal("/api/v1/code/sessions/abc/tree", peer.Requests[0].Path);
        Assert.Equal("/api/v1/code/sessions/abc/tree?limit=250", peer.Requests[1].Path);
        Assert.Equal("/api/v1/code/sessions/abc/tree?limit=500&q=docs%2F3%20%26%20%23&cursor=alpha%2B%2F%3D%26%25",
            peer.Requests[2].Path);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CodeConnection.ReadTreeAsync(api, "abc", null, null, 501));
        await Assert.ThrowsAsync<ArgumentException>(() => CodeConnection.ReadTreeAsync(api, "abc", new string('q', 513), null, 250));
        await Assert.ThrowsAsync<JsonException>(() => CodeConnection.ReadTreeAsync(api, "abc", null, page.Next, 250));
    }

    [Theory]
    [InlineData("""{"files":["../bad"]}""")]
    [InlineData("""{"files":["x","y"],"next":"more"}""")]
    [InlineData("""{"files":["x"],"next":" "}""")]
    public async Task FileListingRejectsUnsafeAndMalformedPages(string body)
    {
        using var peer = new Peer(HttpStatusCode.OK, body);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<JsonException>(() => CodeConnection.ReadTreeAsync(api, "abc", null, null, 1));
    }

    [Fact]
    public async Task RejectsSnapshotForDifferentSession()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<JsonException>(() => client.GetAsync("def"));
    }

    [Theory]
    [InlineData("http://test.invalid/api/v1")]
    [InlineData("https://user:test@test.invalid/api/v1")]
    [InlineData("https://test.invalid/api/v1?x=y")]
    [InlineData("https://test.invalid/api/v1#x")]
    [InlineData("https://test.invalid/")]
    [InlineData("file:///api/v1")]
    public async Task RejectsUnsafePairingTargetsBeforeExchange(string endpoint)
        => await Assert.ThrowsAsync<ArgumentException>(() => CodeConnection.PairAsync(new Uri(endpoint), "example"));

    [Fact]
    public async Task RecoveryRequiresSeparateSnapshotAndReviewActions()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var reviewed = await client.GetAsync("abc");
        var blocked = reviewed with { State = "blocked", TargetId = "local", InterruptedBase = "base", Review = null };
        var access = new CodeCapabilities(true, 1, true, true, [new("local", "demo", "main", "pc", Interactive: true)],
            ["snapshot", "recover", "commit"], Interactive: true);
        Assert.True(access.Allows(blocked, "snapshot"));
        Assert.False(access.Allows(blocked, "recover"));
        Assert.False((access with { Actions = [] }).Allows(blocked, "snapshot"));
        Assert.False(access.Allows(blocked with { TargetId = "other" }, "snapshot"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ActAsync(Guid.NewGuid(), blocked, "recover"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ActAsync(Guid.NewGuid(), reviewed, "recover"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ActAsync(Guid.NewGuid(), blocked, "snapshot", "extra"));
        Assert.Single(peer.Requests);
        await client.ActAsync(Guid.NewGuid(), blocked, "snapshot");
        var retained = blocked with { Version = 3, Review = reviewed.Review };
        Assert.True(access.Allows(retained, "recover"));
        Assert.False(access.Allows(retained, "commit"));
        Assert.False(access.Allows(retained, "snapshot"));
        await client.ActAsync(Guid.NewGuid(), retained, "recover");
        using var snapshot = JsonDocument.Parse(peer.Requests[1].Body);
        using var verify = JsonDocument.Parse(peer.Requests[2].Body);
        Assert.Equal("base", snapshot.RootElement.GetProperty("revision").GetString());
        Assert.Equal("r2", verify.RootElement.GetProperty("revision").GetString());
        Assert.Equal(3, verify.RootElement.GetProperty("version").GetInt32());
    }

    [Theory]
    [InlineData("stage")]
    [InlineData("unstage")]
    public async Task StageActionsAreBoundToVersionRevisionAndPath(string action)
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var session = await client.GetAsync("abc");
        var changed = session with { Review = session.Review! with { Files = [new CodeChange("docs/a.md", "M")] } };
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.ActAsync(Guid.NewGuid(), changed, action));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ActAsync(Guid.NewGuid(), changed, action, path: "docs/b.md"));
        Assert.Single(peer.Requests);
        await client.ActAsync(Guid.NewGuid(), changed, action, path: "docs/a.md");
        using var sent = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal(action, sent.RootElement.GetProperty("action").GetString());
        Assert.Equal(2, sent.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("r2", sent.RootElement.GetProperty("revision").GetString());
        Assert.Equal("docs/a.md", sent.RootElement.GetProperty("path").GetString());
    }

    [Theory]
    [InlineData("staged", "unstageHunk")]
    [InlineData("unstaged", "stageHunk")]
    public async Task HunkChangesBindScopedTreesToSessionRevisionAndNeverSendPatch(string scope, string action)
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var session = await api.GetAsync("abc") with { TargetId = "example" };
        var permissions = new CodeCapabilities(true, 1, true, true,
            [new("example", "Example", "main", "Docker", Interactive: true)], ["stageHunk", "unstageHunk"], true, ReviewScopes: true);
        const string patch = "diff --git a/file b/file\nindex 100..200\n--- a/file\n+++ b/file\n" +
            "@@ -1 +1 @@\n-old\n+new\u2028@@ -7 +8 @@\n@@ -19,2 +19,2 @@ in a function\n safe\n-test\n+fixed\n";
        var comparison = new CodeReview(scope == "staged" ? "index" : "r2", patch, false, [],
            [new("file", "M")], scope == "staged" ? "head" : "index");
        const string chosen = "@@ -19,2 +19,2 @@";
        Assert.Equal(["@@ -1 +1 @@", chosen], CodeDiff.Parse(comparison).Single().Lines
            .Select(line => line.HunkRange).OfType<string>());
        Assert.False((permissions with { Actions = ["stageHunk"] }).CanStageHunks(session));
        Assert.False((permissions with { Interactive = false }).CanStageHunks(session));
        Assert.False((permissions with { ReviewScopes = false }).CanStageHunks(session));
        var unpaired = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            unpaired.ChangeHunkAsync(Guid.NewGuid(), permissions, session, new CodeHunkSelection(comparison, scope, "file", chosen)));
        foreach (var invalid in new[] {
            comparison with { Base = null }, comparison with { Truncated = true }, comparison with { Files = [new("file", "A")] },
            comparison with { Diff = patch + "\uFFFD" }, comparison with { Diff = patch.Replace("index", "old mode") },
            comparison with { Diff = patch + chosen + "\n" }
        })
            await Assert.ThrowsAsync<ArgumentException>(() =>
                api.ChangeHunkAsync(Guid.NewGuid(), permissions, session, new CodeHunkSelection(invalid, scope, "file", chosen)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.ChangeHunkAsync(Guid.NewGuid(), permissions, session, new CodeHunkSelection(comparison, "branch", "file", chosen)));
        Assert.Single(peer.Requests);
        await api.ChangeHunkAsync(Guid.NewGuid(), permissions, session, new CodeHunkSelection(comparison, scope, "file", chosen));
        using var body = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal(action, body.RootElement.GetProperty("action").GetString());
        Assert.Equal("r2", body.RootElement.GetProperty("revision").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("version").GetInt32());
        Assert.Equal($"{comparison.Base}:{comparison.Revision}:{chosen}", body.RootElement.GetProperty("hunk").GetString());
        Assert.DoesNotContain("fixed", peer.Requests[1].Body);
    }

    [Fact]
    public async Task PublicationIsBoundToCurrentCommitAndPairingAuthority()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var assistant = new CodeSessionsClient(http, peer, peer, peer);
        var paired = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var detail = await assistant.GetAsync("abc");
        var current = detail with
        {
            Destination = "target",
            CommitSha = "abc123",
            CommitRevision = detail.Review!.Revision,
            Review = detail.Review with { Truncated = false }
        };
        var hosted = current with { Github = true };
        var caps = new CodeCapabilities(true, 1, true, true, [], ["commit", "push", "draft"]);
        var unchanged = current with
        {
            Review = current.Review with { Files = [] },
            CommitSha = null,
            CommitRevision = null
        };
        Assert.False(caps.Allows(unchanged, "commit"));
        Assert.True(caps.Allows(unchanged with { CommitSha = "abc123", CommitRevision = "prior" }, "commit"));
        Assert.False(caps.Allows(current, "commit"));
        Assert.True(caps.Allows(hosted, "push"));
        Assert.False(caps.Allows(current with { CommitRevision = "stale" }, "push"));
        Assert.False((current with { Review = null, CommitRevision = null }).HasPushTarget);

        foreach (var client in new[] { assistant, paired })
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                client.ActAsync(Guid.NewGuid(), unchanged, "commit", "No changes"));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                client.ActAsync(Guid.NewGuid(), current, "commit", "Duplicate"));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                client.ActAsync(Guid.NewGuid(), current with { CommitRevision = "stale" }, "push"));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                client.ActAsync(Guid.NewGuid(), current with { Pushed = current.CommitSha }, "push"));
        }

        await Assert.ThrowsAsync<ArgumentException>(() => paired.ActAsync(Guid.NewGuid(), hosted, "push"));
        await Assert.ThrowsAsync<ArgumentException>(() => paired.ActAsync(Guid.NewGuid(),
            hosted with { Pushed = hosted.CommitSha }, "draft", "Draft"));
        Assert.Single(peer.Requests);

        await paired.ActAsync(Guid.NewGuid(), current, "push");
        await assistant.ActAsync(Guid.NewGuid(), hosted, "push");
        Assert.Equal(3, peer.Requests.Count);
    }

    [Fact]
    public async Task ValidatesReviewAndSendsOnlyTypedActions()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var detail = await client.GetAsync("abc");
        var caps = new CodeCapabilities(true, 1, true, true, [], ["push", "comment"]);
        Assert.False(caps.Allows(detail, "push"));
        Assert.False(caps.Allows(detail with { Destination = "local" }, "push"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.ActAsync(Guid.NewGuid(), detail with { Destination = "local" }, "push"));
        var verified = detail with { Destination = "local", CommitSha = "123", CommitRevision = "r2" };
        Assert.False(caps.Allows(verified, "push"));
        verified = verified with { Review = verified.Review! with { Truncated = false } };
        Assert.True(caps.Allows(verified, "push"));
        Assert.False(caps.Allows(verified with { CommitRevision = "r1" }, "push"));
        Assert.False(caps.Allows(verified with { Pushed = "123" }, "push"));
        Assert.False(caps.Allows(detail, "commit"));
        Assert.False(caps.Allows(detail with { State = "blocked" }, "comment"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ActAsync(Guid.NewGuid(), detail, "push"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ActAsync(Guid.NewGuid(), detail, "unknown"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ActAsync(Guid.NewGuid(), detail, "comment", "message", "x"));
        Assert.Single(peer.Requests);

        await client.ActAsync(Guid.NewGuid(), detail, "comment", "Check the date");
        Assert.Equal("/api/v1/code/sessions/abc/actions", peer.Requests[1].Path);
        using var sent = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal("r2", sent.RootElement.GetProperty("revision").GetString());
        Assert.Equal("comment", sent.RootElement.GetProperty("action").GetString());
        Assert.Equal(2, sent.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task ModelSwitchesAndQueuedTurnsAreBoundToTheReviewedSession()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var detail = await client.GetAsync("abc");
        var caps = new CodeCapabilities(true, 1, true, true, [], Model: "qa", Models: ["qa", "new"]);
        var picker = new CodeModelChoice();
        Assert.Null(picker.Resolve(caps, detail, "new"));
        caps = caps with { TurnModels = true };
        Assert.Equal("qa", picker.Resolve(caps, detail, null));
        Assert.Equal("new", picker.Resolve(caps, detail, "new"));
        Assert.Equal("new", picker.Resolve(caps, detail with { Model = "new" }, "qa"));
        Assert.Equal("qa", picker.Resolve(caps, detail with { Id = "other" }, "new"));
        Assert.Null(picker.Resolve(caps with { Models = ["qa"] }, detail, "new"));
        await client.FollowUpAsync(detail.Id, Guid.NewGuid(), detail.Version, "Continue", "new", null);
        await client.FollowUpAsync(detail.Id, Guid.NewGuid(), detail.Version, "Queue", "other", "attempt");
        await client.ContinueAsync(detail.Id, Guid.NewGuid(), detail.Version, "Old API");
        Assert.EndsWith("/turns", peer.Requests[1].Path);
        Assert.EndsWith("/queue", peer.Requests[2].Path);
        using var turn = JsonDocument.Parse(peer.Requests[1].Body);
        using var queue = JsonDocument.Parse(peer.Requests[2].Body);
        Assert.Equal("new", turn.RootElement.GetProperty("model").GetString());
        Assert.False(turn.RootElement.TryGetProperty("attempt", out _));
        Assert.Equal("attempt", queue.RootElement.GetProperty("attempt").GetString());
        Assert.DoesNotContain("model", peer.Requests[3].Body);
    }

    [Fact]
    public async Task DraftRequiresPublishedRevisionAndExplicitAction()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var detail = await client.GetAsync("abc");
        var caps = new CodeCapabilities(true, 1, true, true, [], ["draft"]);
        var synced = detail with
        {
            Github = true,
            Pushed = "sha",
            CommitSha = "sha",
            Destination = "example",
            CommitRevision = "r2",
            Review = detail.Review! with { Truncated = false }
        };
        Assert.False(caps.Allows(synced with { Github = false }, "draft"));
        Assert.False(caps.Allows(synced with { Pushed = "previous" }, "draft"));
        Assert.False(caps.Allows(synced with { PullRequest = "opened" }, "draft"));
        Assert.True(caps.Allows(synced, "draft"));
        await client.ActAsync(Guid.NewGuid(), synced, "draft", "Review");
        using var post = JsonDocument.Parse(peer.Requests.Last().Body);
        Assert.Equal("draft", post.RootElement.GetProperty("action").GetString());
        Assert.Equal("r2", post.RootElement.GetProperty("revision").GetString());
    }

    [Fact]
    public async Task RoutinesReadBoundedHistoryAndRejectInvalidSessionReferences()
    {
        var routine = new CodeRoutine("id", "Tests", "target", null, "checks", "", "revision");
        var run = new CodeRoutineRun("recent", "review", DateTimeOffset.UtcNow, "unknown");
        string List(params CodeRoutineRun[] history)
            => JsonSerializer.Serialize(new CodeRoutineList([routine with { RecentRuns = history }]), GaiaJson.Options);
        using var peer = new Peer(HttpStatusCode.OK, List(run, run with { Id = "past", SavedChecks = "failed" }))
        {
            More = new Queue<string>([List(run with { Id = "../off-scope" }), List(run, run),
                List(run with { SavedChecks = "ok" }), List(run with { UpdatedAt = default }),
                List(Enumerable.Range(1, 6).Select(i => run with { Id = $"run{i}" }).ToArray())])
        };
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var history = Assert.Single(await client.RoutinesAsync()).RecentRuns!;
        Assert.Equal("recent", history[0].Id);
        Assert.Contains("No saved check result", history[0].Summary);
        Assert.Contains("Ready for review", history[0].Heading);
        Assert.Contains("Unknown status", (history[0] with { State = "unrecognized" }).Heading);
        Assert.Contains("Saved checks failed", history[1].Summary);
        for (int i = 0; i < 5; i++) await Assert.ThrowsAsync<JsonException>(() => client.RoutinesAsync());
    }

    [Fact]
    public async Task RoutinesUseOnlyApprovedIdentityAndScheduleBoundaries()
    {
        var routine = new CodeRoutine("lint", "Run tests", "main", null, "checks", "Run the approved tests.", "r1");
        var caps = new CodeCapabilities(true, 1, true, true, [new("main", "Calendar", "develop", "Docker")], Routines: true);
        var available = JsonSerializer.Serialize(new CodeRoutineList([routine]), GaiaJson.Options);
        var scheduled = JsonSerializer.Serialize(new CodeRoutineList([routine with
        {
            Schedule = new("bound", DateTimeOffset.UtcNow.AddHours(1), 30, 60)
        }]), GaiaJson.Options);
        using var peer = new Peer(HttpStatusCode.OK, available) { More = new Queue<string>([Review, scheduled, available]) };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var first = Assert.Single(await api.RoutinesAsync());
        Assert.Equal(routine, first);
        Assert.Contains("No model", first.Describe(caps));
        Assert.Contains("develop", first.Describe(caps));
        Assert.Null(first.Target(caps with { Routines = false }));
        Assert.Null(first.Target(caps with { Targets = [] }));
        var key = Guid.NewGuid();
        await api.RunRoutineAsync(first, key);
        var active = Assert.Single(await api.ScheduleAsync(first, Guid.NewGuid(), 60, 30));
        Assert.NotNull(active.Schedule);
        await Assert.ThrowsAsync<ArgumentException>(() => api.ScheduleAsync(active, Guid.NewGuid(), 60, 1));
        await Assert.ThrowsAsync<ArgumentException>(() => api.CancelScheduleAsync(first, Guid.NewGuid()));
        Assert.Null(Assert.Single(await api.CancelScheduleAsync(active, Guid.NewGuid())).Schedule);
        Assert.Equal(4, peer.Requests.Count);
        Assert.Equal("/api/v1/code/routines", peer.Requests[1].Path);
        Assert.Equal("/api/v1/code/schedules", peer.Requests[3].Path);
        using var run = JsonDocument.Parse(peer.Requests[1].Body);
        Assert.Equal(key, run.RootElement.GetProperty("requestId").GetGuid());
        Assert.Equal("r1", run.RootElement.GetProperty("revision").GetString());
        Assert.Equal(3, run.RootElement.EnumerateObject().Count());
        using var schedule = JsonDocument.Parse(peer.Requests[2].Body);
        Assert.Equal(30, schedule.RootElement.GetProperty("limit").GetInt32());
        Assert.Equal(60, schedule.RootElement.GetProperty("intervalMinutes").GetInt32());
        using var cancel = JsonDocument.Parse(peer.Requests[3].Body);
        Assert.Equal("bound", cancel.RootElement.GetProperty("cancel").GetString());
        Assert.False(cancel.RootElement.TryGetProperty("limit", out _));
    }

    [Theory]
    [InlineData(59, 2)]
    [InlineData(10081, 2)]
    [InlineData(60, 0)]
    [InlineData(60, 31)]
    public async Task RejectsUnboundedSchedulesBeforeTransport(int minutes, int limit)
    {
        using var peer = new Peer(HttpStatusCode.OK, "unused");
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var task = new CodeRoutine("review", "Review", "main", "luna", "review", "Inspect", "r1");
        Assert.True(CodeSchedule.InBounds(10080, 30));
        Assert.False(CodeSchedule.InBounds(60.5, 2));
        Assert.False(CodeSchedule.InBounds(60, double.NaN));
        Assert.False(CodeSchedule.InBounds(60, 1.5));
        Assert.False(CodeSchedule.InBounds(double.PositiveInfinity, 1));
        Assert.True(CodeSchedule.InBounds(60, 1));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ScheduleAsync(task, Guid.NewGuid(), minutes, limit));
        Assert.Empty(peer.Requests);
    }

    [Fact]
    public async Task HostedChecksAreBoundToPushedShaAndNeverBecomeLocalEvidence()
    {
        var report = new CodeCiReport("pushed", "unknown", [new("build", "skipped")], true);
        using var peer = new Peer(HttpStatusCode.OK, Review)
        {
            More = new Queue<string>([JsonSerializer.Serialize(report, GaiaJson.Options),
                JsonSerializer.Serialize(report with { Sha = "other" }, GaiaJson.Options)])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var session = await api.GetAsync("abc");
        await Assert.ThrowsAsync<ArgumentException>(() => api.HostedChecksAsync(session));
        var pushed = session with { Github = true, Pushed = "pushed" };
        var caps = new CodeCapabilities(true, 1, true, true, null, Ci: true);
        Assert.True(caps.CanInspectCi(pushed));
        Assert.False((caps with { Ci = false }).CanInspectCi(pushed));
        var result = await api.HostedChecksAsync(pushed);
        Assert.Contains("Partial", result.Summary);
        Assert.Equal("skipped", Assert.Single(result.Checks).Status);
        Assert.False(pushed.ReadyToPublish);
        Assert.Equal("/api/v1/code/sessions/abc/ci", peer.Requests[1].Path);
        await Assert.ThrowsAsync<JsonException>(() => api.HostedChecksAsync(pushed));
    }

    private sealed class Peer(HttpStatusCode status, string response) : HttpMessageHandler, IGaiaEndpointProvider,
        IGaiaTokenProvider, IGaiaAuthRefreshHandler, IGaiaAuthorizationNotifications
    {
        public List<(string Path, string Body)> Requests { get; } = [];

        public bool SwitchAccount { get; init; }

        public string? RefreshResult { get; init; }

        public Queue<string> More { get; init; } = new();

        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public string ApiBaseUrl => "https://test.invalid/api/v1";

        public string? GetAccessToken() => "fixture";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(RefreshResult);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("fixture", request.Headers.Authorization?.Parameter);
            Requests.Add((request.RequestUri!.PathAndQuery, request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            if (SwitchAccount)
            {
                AuthorizationGeneration++;
                AuthorizationChanged?.Invoke();
            }

            var body = Requests.Count > 1 && More.TryDequeue(out var next) ? next : response;
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }
}
