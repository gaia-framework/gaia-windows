using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task SteerTargetsTheCurrentAttemptEvenWhenTheQueueIsFull()
    {
        const string detail = """
            {"id":"abc","state":"running","version":9,"attempt":"run","steerable":true,"queuedPrompt":"Later",
             "steering":[{"id":"now","prompt":"Only read","status":"pending","at":"2026-12-26T18:14:00Z"}],
             "history":[{"prompt":"Task","summary":"Result",
               "steering":[{"id":"then","prompt":"Review","status":"applied","at":"2026-12-26T18:12:00Z"}]}]}
            """;
        using var peer = new Peer(HttpStatusCode.OK, detail);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var capabilities = new CodeCapabilities(true, 1, true, true, null) { Steering = true };
        var session = JsonSerializer.Deserialize<CodeSession>(detail, JsonSerializerOptions.Web)!;
        Assert.False(session.CanQueue);
        Assert.True(capabilities.CanSteer(session));

        var key = Guid.NewGuid();
        var updated = await api.SteerAsync(capabilities, session, key, "Only read");
        var request = Assert.Single(peer.Requests);
        Assert.Equal("/api/v1/code/sessions/abc/steer", request.Path);
        var body = JsonSerializer.Deserialize<JsonElement>(request.Body);
        Assert.Equal(3, body.EnumerateObject().Count());
        Assert.Equal("run", body.GetProperty("attempt").GetString());
        Assert.Equal("Only read", body.GetProperty("prompt").GetString());
        Assert.Equal(key, body.GetProperty("requestId").GetGuid());
        Assert.Equal("pending", Assert.Single(updated.Steering!).Status);
        Assert.Equal("applied", Assert.Single(Assert.Single(updated.History!).Steering!).Status);

        Assert.False((capabilities with { Steering = false }).CanSteer(session));
        Assert.False((capabilities with { CanCreate = false }).CanSteer(session));
        Assert.False(capabilities.CanSteer(session with { Attempt = " " }));
        Assert.False(capabilities.CanSteer(session with { Steerable = false }));
        Assert.False(capabilities.CanSteer(session with { Approval = new("id", "review", default, []) }));
        Assert.False(capabilities.CanSteer(session with { Routine = new("id", "Review", "event", "1") }));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            api.SteerAsync(capabilities, session with { State = "review" }, key, "check"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            api.SteerAsync(capabilities, session, key, new string('x', 4001)));
        Assert.Single(peer.Requests);
    }
}
