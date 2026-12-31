using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task CheckoutScopeIsCreationOnlyAndEmptySelectionStaysExplicit()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var scope = new CodeCheckoutOptions("read", "develop", ["calendar-ios"]);
        var creation = new CodeAgentOptions(null) { Checkout = scope };
        await api.CreateTurnAsync(Guid.NewGuid(), "calendar", "Read", new(), creation);
        await api.CreateTurnAsync(Guid.NewGuid(), "calendar", "Just here", new(),
            creation with { Checkout = new("workspace", AdditionalTargetIds: []) });
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 1, "Continue", new());
        peer.More.Enqueue("""{"id":"call"}""");
        var voice = new CodeVoiceTask("calendar", "m") { Checkout = scope };
        var speech = new CodeSpeechClient(api);
        await speech.StartTaskCallAsync(voice, new("test", "live", "oak"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            speech.StartTaskCallAsync(voice with { Checkout = new("full") }, new("test", "live", "oak")));
        await Assert.ThrowsAsync<ArgumentException>(() => api.CreateTurnAsync(Guid.NewGuid(), "calendar", "Run", new(),
            creation with { Checkout = new(AdditionalTargetIds: ["calendar"]) }));

        var requests = peer.Requests.Select(r => JsonSerializer.Deserialize<JsonElement>(r.Body)).ToArray();
        Assert.Equal(4, requests.Length);
        foreach (var body in new[] { requests[0], requests[3].GetProperty("newTask") })
        {
            Assert.Equal("read", body.GetProperty("accessMode").GetString());
            Assert.Equal("develop", body.GetProperty("baseBranch").GetString());
            Assert.Equal("calendar-ios", Assert.Single(body.GetProperty("additionalTargetIds").EnumerateArray()).GetString());
        }

        Assert.False(requests[1].TryGetProperty("accessMode", out _));
        Assert.Empty(requests[1].GetProperty("additionalTargetIds").EnumerateArray());
        Assert.False(requests[2].TryGetProperty("additionalTargetIds", out _));
    }

    [Fact]
    public async Task RelatedRepositoryDetailsAreOptionalAndIndependentOfTheParentReview()
    {
        const string snapshot = """
            {"id":"abc","title":"Update clients","repository":"Calendar","branch":"develop","host":"Managed Docker",
            "model":"qa","state":"review","version":2,"updatedAt":"2026-12-23T12:00:00Z",
            "accessMode":"read","baseBranch":"main",
            "relatedTasks":[{"id":"child","targetId":"desktop","repository":"Widgets","host":"Studio","branch":"fix/widget",
            "version":4,"state":"running","needsInput":true,"revision":"r4","changedFiles":1,"checks":["failed"],
            "pullRequest":"https://github.com/example/widgets/pull/2","pullRequestReady":true}]}
            """;
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        Assert.Null((await api.GetAsync("abc")).RelatedTasks);
        peer.More.Enqueue(snapshot);
        var parent = await api.GetAsync("abc");
        Assert.Equal("read", parent.AccessMode);
        Assert.Equal("main", parent.BaseBranch);
        var child = Assert.Single(parent.RelatedTasks!);
        Assert.Equal("Running", child.StateLabel);
        Assert.True(child.NeedsInput);
        Assert.Equal("failed", Assert.Single(child.Checks!));
        Assert.True(child.PullRequestReady);
        Assert.Null(parent.PullRequest);
    }

    [Fact]
    public async Task OnlyExplicitForegroundTurnsCarryTheDisplayedGitHubHead()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var head = new string('a', 40);
        var options = new CodeTurnOptions { GithubHead = head };

        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Explain this change", options);
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Queue", options, "attempt");
        await api.CreateTurnAsync(Guid.NewGuid(), "demo", "New task", options);
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "Handoff", new CodeTurnOptions());
        await api.ContinueAsync("abc", Guid.NewGuid(), 2, "Continue");
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 2, "No head", options with { GithubHead = " " });
        peer.More.Enqueue("""{"id":"call"}""");
        await new CodeSpeechClient(api).StartTaskCallAsync("abc", new("test", "live", "oak"));

        Assert.EndsWith("/abc/turns", peer.Requests[0].Path);
        Assert.EndsWith("/abc/queue", peer.Requests[1].Path);
        var requests = peer.Requests.Select(r => JsonSerializer.Deserialize<JsonElement>(r.Body)).ToArray();
        Assert.Equal(head, requests[0].GetProperty("githubHead").GetString());
        Assert.False(requests[0].TryGetProperty("action", out _));
        Assert.All(requests.Skip(1), body => Assert.False(body.TryGetProperty("githubHead", out _)));
    }

    [Fact]
    public async Task OnlyNewTextAndVoiceTasksCarryTheChosenBranch()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        const string branch = "feature/time-zone";
        var creation = new CodeAgentOptions(null) { BranchName = branch };

        await api.CreateTurnAsync(Guid.NewGuid(), "demo", "run", new CodeTurnOptions(), creation);
        await api.SubmitTurnAsync("abc", Guid.NewGuid(), 1, "continue", new CodeTurnOptions());
        peer.More.Enqueue("""{"id":"call"}""");
        var voice = new CodeVoiceTask("desktop", "m", ExpectedBase: new string('a', 40)) { BranchName = branch };
        await new CodeSpeechClient(api).StartTaskCallAsync(voice, new("test", "live", "oak"));

        var requests = peer.Requests.Select(r => JsonSerializer.Deserialize<JsonElement>(r.Body)).ToArray();
        Assert.Equal(branch, requests[0].GetProperty("branchName").GetString());
        Assert.False(requests[1].TryGetProperty("branchName", out _));
        Assert.Equal(branch, requests[2].GetProperty("newTask").GetProperty("branchName").GetString());
        Assert.Equal(voice.ExpectedBase, requests[2].GetProperty("newTask").GetProperty("expectedBase").GetString());
        await Assert.ThrowsAsync<ArgumentException>(() => api.CreateTurnAsync(Guid.NewGuid(), "demo", "work",
            new CodeTurnOptions(), creation with { BranchName = new string('a', 129) }));
        Assert.Equal(3, peer.Requests.Count);
    }

    [Fact]
    public async Task PairedPublicationIsBoundToTheReviewedCommitAndExplicitBranch()
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        var source = await api.GetAsync("abc");
        var hosted = source with
        {
            Github = true,
            Destination = "github.com/sample/calendar",
            Branch = "feature/day",
            CommitSha = new string('f', 40),
            CommitRevision = source.Review!.Revision,
            Review = source.Review with { Truncated = false },
            GithubActions = ["push"]
        };
        var pushed = hosted with { Pushed = hosted.CommitSha, GithubActions = ["draft"] };
        Assert.Null(hosted.FollowUpGithubHead);
        Assert.Equal(hosted.CommitSha, pushed.FollowUpGithubHead);
        Assert.Null((pushed with { State = "running" }).FollowUpGithubHead);
        Assert.Null((pushed with { Github = false }).FollowUpGithubHead);
        Assert.Null((pushed with { Pushed = "previous" }).FollowUpGithubHead);
        Assert.Null((pushed with { Pushed = " ", CommitSha = " " }).FollowUpGithubHead);
        Assert.DoesNotContain("followUpGithubHead", JsonSerializer.Serialize(pushed, GaiaJson.Options));
        var read = hosted with { AccessMode = "read" };
        var capabilities = new CodeCapabilities(true, 1, true, true, null, ["rerun", "commit"], Interactive: true);
        Assert.False(capabilities.CanEdit(read));
        Assert.False(capabilities.Allows(read, "rerun"));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ActAsync(Guid.NewGuid(), read, "push"));
        var draft = pushed with { PullRequest = "https://github.com/sample/calendar/pull/1", GithubActions = ["ready"] };
        var ready = draft with { PullRequestReady = true, GithubActions = ["merge"] };
        Assert.EndsWith("1 check passed", ready.PublicationSummary);

        await Assert.ThrowsAsync<ArgumentException>(() => api.ActAsync(Guid.NewGuid(), hosted with { GithubActions = [] }, "push"));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ActAsync(Guid.NewGuid(), pushed with { Pushed = "old" }, "draft", "Test"));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ActAsync(Guid.NewGuid(), draft with { GithubActions = null }, "ready"));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ActAsync(Guid.NewGuid(), ready, "merge", "main"));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ActAsync(Guid.NewGuid(), ready with { MergedSha = "merged" }, "merge", ready.Branch));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ActAsync(Guid.NewGuid(), ready with { Review = source.Review }, "merge", ready.Branch));
        Assert.Single(peer.Requests);

        await api.ActAsync(Guid.NewGuid(), hosted, "push");
        await api.ActAsync(Guid.NewGuid(), pushed, "draft", "Update the week view");
        await api.ActAsync(Guid.NewGuid(), draft, "ready");
        await api.ActAsync(Guid.NewGuid(), ready, "merge", ready.Branch);
        var actions = peer.Requests.Skip(1).Select(r => JsonSerializer.Deserialize<JsonElement>(r.Body)).ToArray();
        Assert.Equal(["push", "draft", "ready", "merge"], actions.Select(x => x.GetProperty("action").GetString()));
        Assert.All(actions, a => Assert.Equal(ready.Review!.Revision, a.GetProperty("revision").GetString()));
        Assert.Equal(ready.Branch, actions[^1].GetProperty("body").GetString());
    }
}
