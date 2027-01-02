using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Net;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    private static readonly CodeCapabilities Recovery = new(true, 1, true, true,
        [new("calendar", "Calendar", "main", "Local Agent", Local: true)], ["rerun"], Projects: true, Archive: true)
    { FailureRecovery = true };

    private const string FailureJson = """
        {"id":"task-1","version":4,"state":"failed","title":"Check calendar defaults","repository":"Calendar",
         "targetId":"calendar","host":"Local Agent","branch":"feature/day","model":"test","updatedAt":"2027-01-01T00:00:00.000Z",
         "attentionReason":"failure","failure":{"id":"failure-a","phase":"verification","outcome":"incomplete",
         "retryCheck":true,"revision":"abc123"},"review":{"revision":"abc123","base":"123abc","files":[{"path":"example.md","status":"A"}],
         "checks":[],"diff":"+example","truncated":false}}
        """;

    private static CodeSession Incomplete => JsonSerializer.Deserialize<CodeSession>(FailureJson, GaiaJson.Options)!;

    [Fact]
    public async Task AcknowledgmentUsesOrganizationVersionAndExactOccurrence()
    {
        const string organization = """
            {"version":7,"projects":[],"items":[{"sessionId":"task-1","pinned":false,"acknowledgedFailureId":"failure-a"}]}
            """;
        using var peer = new Peer(HttpStatusCode.OK, organization);
        peer.More.Enqueue("""{"version":8,"projects":[],"items":[]}""");
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer);
        var failed = Incomplete;
        var projects = await client.AcknowledgeFailureAsync(Recovery, new([], [], 6), failed, true);
        var mark = Assert.Single(projects.Items);
        Assert.False((failed with { Version = 9 }).NeedsAttention(mark));
        Assert.True((failed with { Failure = failed.Failure! with { Id = "failure-b" } }).NeedsAttention(mark));
        Assert.True((failed with { State = "blocked" }).NeedsAttention(mark));
        Assert.True((failed with { State = "running", Question = new("q", "Choose?", []) }).NeedsAttention(mark));
        Assert.True((failed with { AttentionReason = "approval" }).NeedsAttention(mark));
        Assert.False((failed with { State = "stopped", AttentionReason = "question" }).NeedsAttention(null));
        var undone = await client.AcknowledgeFailureAsync(Recovery, projects, failed, false);
        Assert.Empty(undone.Items);
        using var body = JsonDocument.Parse(peer.Requests[1].Body);
        var root = body.RootElement;
        Assert.Equal("/api/v1/code/projects", peer.Requests[1].Path);
        Assert.Equal("acknowledgeFailure", root.GetProperty("action").GetString());
        Assert.Equal(7, root.GetProperty("version").GetInt64());
        Assert.Equal("failure-a", root.GetProperty("failureId").GetString());
        Assert.Equal("task-1", root.GetProperty("sessionId").GetString());
        Assert.False(root.GetProperty("acknowledged").GetBoolean());
        Assert.Equal(5, root.EnumerateObject().Count());
    }

    [Fact]
    public async Task CheckOnlyRetryRequiresRetainedEvidenceAndCannotSendAPrompt()
    {
        var current = Incomplete;
        var requestId = Guid.NewGuid();
        using var peer = new Peer(HttpStatusCode.OK, FailureJson);
        using var http = new HttpClient(peer);
        var client = new CodeSessionsClient(http, peer, peer, peer) { Paired = true };
        Assert.Contains("Changes saved", current.FailureSummary());
        Assert.DoesNotContain("Changes saved", (current with { Review = null }).FailureSummary());
        Assert.False((Recovery with { FailureRecovery = false }).CanRetryCheck(current));
        Assert.False((Recovery with { Targets = [] }).CanRetryCheck(current));
        Assert.False(Recovery.Allows(current, "rerun"));
        Assert.False(Recovery.Allows(current, "commit"));
        foreach (var invalid in new[] {
            current with { Failure = null }, current with { Review = null }, current with { AccessMode = "read" },
            current with { CheckConfigured = false }, current with { State = "stopped" },
            current with { Failure = current.Failure! with { Revision = "moved" } },
            current with { Failure = current.Failure! with { Phase = "execution" } },
            current with { Failure = current.Failure! with { Outcome = "unknown" } },
            current with { Failure = current.Failure! with { RetryCheck = false } } })
            await Assert.ThrowsAsync<ArgumentException>(() => client.RetryCheckAsync(requestId, Recovery, invalid));
        Assert.Empty(peer.Requests);
        await client.RetryCheckAsync(requestId, Recovery, current);
        var call = Assert.Single(peer.Requests);
        Assert.Equal("/api/v1/code/sessions/task-1/actions", call.Path);
        using var body = JsonDocument.Parse(call.Body);
        var root = body.RootElement;
        Assert.Equal("rerun", root.GetProperty("action").GetString());
        Assert.Equal(requestId, root.GetProperty("requestId").GetGuid());
        Assert.Equal(4, root.GetProperty("version").GetInt64());
        Assert.Equal("failure-a", root.GetProperty("failureId").GetString());
        Assert.Equal("abc123", root.GetProperty("revision").GetString());
        Assert.Equal(5, root.EnumerateObject().Count());
    }

    [Fact]
    public void LegacyAndStoppedSessionsKeepSafeDefaults()
    {
        var session = Incomplete with { AttentionReason = null, Failure = null };
        Assert.True(session.CanContinue);
        Assert.True(session.NeedsAttention(null));
        Assert.False(Recovery.CanAcknowledge(session));
        var verdict = session with { State = "review", Review = session.Review! with { Checks = [new("test", "failed", "error")] } };
        Assert.True(verdict.NeedsAttention(null));
        Assert.True(Recovery.Allows(verdict, "rerun"));
        Assert.False(Recovery.Allows(verdict with { CheckConfigured = false }, "rerun"));
        Assert.False((verdict with { State = "stopping", Question = new("q", "Old?", []) }).NeedsAttention(null));
        var denied = JsonSerializer.Deserialize<CodeSession>(FailureJson.Replace("\"version\":4", "\"version\":4,\"canContinue\":false"), GaiaJson.Options);
        Assert.False(denied!.CanContinue);
    }
}
