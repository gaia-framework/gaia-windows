using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task DelegationIsOptInAndLimitedToSupportedModes()
    {
        var capabilities = new CodeCapabilities(true, 1, true, true, []);
        Assert.False(capabilities.SupportsDelegation("team"));
        capabilities = capabilities with { DelegationModes = ["standard", "unknown"] };
        Assert.True(capabilities.SupportsDelegation("standard"));
        Assert.False(capabilities.SupportsDelegation("team"));
        Assert.False(capabilities.SupportsDelegation("unknown"));
        Assert.False((capabilities with { CanCreate = false }).SupportsDelegation("standard"));

        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        await api.CreateAsync(Guid.NewGuid(), "demo", "inspect");
        Assert.DoesNotContain("delegation", peer.Requests.Last().Body);
        foreach (var mode in new[] { "standard", "team" })
        {
            await api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect", new CodeTurnOptions("m"), new CodeAgentOptions(mode));
            var body = JsonSerializer.Deserialize<JsonElement>(peer.Requests.Last().Body);
            Assert.Equal(mode, body.GetProperty("delegation").GetString());
            Assert.False(body.TryGetProperty("agentEdits", out _));
            Assert.False(body.TryGetProperty("agentWorkspace", out _));
            Assert.False(body.TryGetProperty("attachmentIds", out _));
        }

        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect", new CodeTurnOptions("m"), new CodeAgentOptions("other")));
        Assert.Equal(3, peer.Requests.Count);
    }

    [Theory]
    [InlineData("isolated")]
    [InlineData("shared")]
    public async Task ParallelEditsRequireDelegationAndExplicitConsent(string workspace)
    {
        using var peer = new Peer(HttpStatusCode.OK, Review);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect", new CodeTurnOptions("m"), new CodeAgentOptions(null, workspace)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect", new CodeTurnOptions("m"), new CodeAgentOptions("team", "unsafe")));
        await api.CreateTurnAsync(Guid.NewGuid(), "demo", "inspect", new CodeTurnOptions("m"), new CodeAgentOptions("team", workspace));
        var payload = JsonSerializer.Deserialize<JsonElement>(Assert.Single(peer.Requests).Body);
        Assert.True(payload.GetProperty("agentEdits").GetBoolean());
        Assert.Equal(workspace, payload.GetProperty("agentWorkspace").GetString());

        var speech = new CodeSpeechClient(api);
        var task = new CodeVoiceTask("demo", "m") { Delegation = "standard", AgentWorkspace = workspace };
        await Assert.ThrowsAsync<ArgumentException>(() =>
            speech.StartTaskCallAsync(task with { Delegation = null }, new("test", "live", "oak")));
        peer.More.Enqueue("""{"id":"call"}""");
        await speech.StartTaskCallAsync(task, new("test", "live", "oak"));
        payload = JsonSerializer.Deserialize<JsonElement>(peer.Requests[1].Body).GetProperty("newTask");
        Assert.True(payload.GetProperty("agentEdits").GetBoolean());
        Assert.Equal(workspace, payload.GetProperty("agentWorkspace").GetString());
        Assert.Equal("standard", payload.GetProperty("delegation").GetString());
    }

    [Fact]
    public async Task LocalVoiceEditsRetainTheVerifiedBaseAndDelegation()
    {
        using var peer = new Peer(HttpStatusCode.OK, """{"id":"call"}""");
        using var http = new HttpClient(peer);
        var speech = new CodeSpeechClient(new CodeSessionsClient(http, peer, peer, peer));
        var task = new CodeVoiceTask("local", "m", ExpectedBase: new string('b', 40))
        {
            Delegation = "team",
            AgentWorkspace = "isolated"
        };

        await speech.StartTaskCallAsync(task, new("test", "live", "oak"));
        var payload = JsonSerializer.Deserialize<JsonElement>(Assert.Single(peer.Requests).Body).GetProperty("newTask");
        Assert.Equal(task.ExpectedBase, payload.GetProperty("expectedBase").GetString());
        Assert.Equal("team", payload.GetProperty("delegation").GetString());
        Assert.Equal("isolated", payload.GetProperty("agentWorkspace").GetString());
        Assert.True(payload.GetProperty("agentEdits").GetBoolean());
    }

    [Fact]
    public async Task PagedTranscriptUsesAnEscapedCursorAndOnlyAcceptsPublicEntries()
    {
        const string message = """
            {"messages":[{"role":"lead","id":"x","at":"2026-12-01T12:00:00Z","text":"Review"}],"before":"p&a/#"}
            """;
        using var peer = new Peer(HttpStatusCode.OK, message);
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var page = await api.GetAgentMessagesAsync("abc", "run:1", "worker-1");
        Assert.Equal("Review", Assert.Single(page.Messages).Text);
        Assert.Equal("/api/v1/code/sessions/abc/agents/worker-1?activity=run%3A1", peer.Requests[0].Path);
        await Assert.ThrowsAsync<JsonException>(() =>
            api.GetAgentMessagesAsync("abc", "run:1", "worker-1", page.Before));
        Assert.EndsWith("&before=p%26a%2F%23", peer.Requests[1].Path);
        await Assert.ThrowsAsync<ArgumentException>(() => api.GetAgentMessagesAsync("abc", "run", "../worker"));
        peer.More.Enqueue(message.Replace("lead", "private"));
        await Assert.ThrowsAsync<JsonException>(() => api.GetAgentMessagesAsync("abc", "run", "worker"));
    }
}
