using System.Net;
using System.Text.Json;
using Gaia.Sdk.Code;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task SpeechUsesPairedRoutesAndDoesNotSubmitTheContentOfSavedAnswers()
    {
        const string catalog = """
            {
                "account":"QA",
                "tts":[{"provider":"qa","model":"reader","label":"Reader","voices":[{"id":"oak","label":"Oak"}]}],
                "calls":[
                    {"provider":"qa","model":"live","label":"Live","voices":[{"id":"oak","label":"Oak"}]},
                    {"provider":"qa","model":"realtime","label":"Realtime","voices":[{"id":"oak","label":"Oak"}],"textInput":true}
                ]
            }
            """;
        const string clip = """{"audio":"AAE=","mimeType":"audio/wav","parts":1}""";
        using var peer = new Peer(HttpStatusCode.OK, catalog)
        {
            More = new([clip, """{"id":"phone"}""",
                """{"ready":true,"closed":false,"events":[{"type":"audio","pcm":"AAE="}]}""",
                """{"ready":true,"closed":false,"events":[]}""",
                """{"closed":true}""",
                """{"messages":[{"id":"reply","text":"Hello","speaker":"assistant","clip":true,"at":"2026-01-01T00:00:00Z"}]}""", clip])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSpeechClient(new CodeSessionsClient(http, peer, peer, peer));
        var profile = await api.GetCatalogAsync();
        Assert.Equal("QA", profile.Account);
        Assert.False(profile.Calls[0].TextInput);
        Assert.True(profile.Calls[1].TextInput);
        Assert.Equal("oak", Assert.Single(Assert.Single(profile.Tts).Voices).Id);
        var choice = new CodeSpeechSelection("qa", "reader", "oak");
        Assert.Equal([0, 1], (await api.ReadAsync("task", 4, choice)).Audio);
        var id = await api.StartTaskCallAsync("task", choice);
        Assert.Equal("phone", id);
        var frame = await api.ExchangeAsync(id, 0, [0, 1]);
        Assert.Equal([0, 1], Assert.Single(frame.Events).Pcm);
        await api.ExchangeAsync(id, 1, text: "Hello");
        await api.StopAsync(id);
        var message = Assert.Single(await api.GetHistoryAsync("task & more"));
        Assert.True(message.Clip);
        await api.ReplayAsync("task", message.Id);
        Assert.Equal(["speech", "speech/read", "voice/start", "voice/exchange", "voice/exchange", "voice/stop",
            "voice/history?sessionId=task%20%26%20more", "voice/replay"],
            peer.Requests.Select(request => request.Path["/api/v1/code/".Length..]));
        JsonElement Body(int index) => JsonSerializer.Deserialize<JsonElement>(peer.Requests[index].Body);
        Assert.Equal(4, Body(1).GetProperty("turn").GetInt32());
        Assert.False(Body(1).TryGetProperty("text", out _));
        Assert.True(Body(2).GetProperty("delegate").GetBoolean());
        Assert.False(Body(2).TryGetProperty("newTask", out _));
        Assert.Equal("AAE=", Body(3).GetProperty("pcm").GetString());
        Assert.Equal(1, Body(4).GetProperty("sequence").GetInt32());
        Assert.False(Body(4).TryGetProperty("pcm", out _));
        Assert.Equal("reply", Body(7).GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("cursor")]
    [InlineData("   ")]
    public async Task RejectsANonAdvancingVoiceHistoryCursor(string cursor)
    {
        var page = JsonSerializer.Serialize(new { messages = Array.Empty<object>(), before = cursor });
        using var peer = new Peer(HttpStatusCode.OK, page);
        using var http = new HttpClient(peer);
        var api = new CodeSpeechClient(new CodeSessionsClient(http, peer, peer, peer));

        await Assert.ThrowsAsync<JsonException>(() => api.GetHistoryPageAsync("code", "cursor"));
        Assert.Single(peer.Requests);
    }

    [Fact]
    public async Task HistoryAndLiveEventsShareOptionalCallGroupingAndStatusMetadata()
    {
        const string line = """
            {"type":"transcript","id":"a","speaker":"assistant","text":"Started","at":"2026-01-01T00:00:00Z","kind":"status","callId":"group"}
            """;
        using var peer = new Peer(HttpStatusCode.OK, $$"""{"ready":true,"closed":false,"events":[{{line}}]}""")
        {
            More = new([$$"""{"messages":[{{line}}]}"""])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSpeechClient(new CodeSessionsClient(http, peer, peer, peer));
        var active = Assert.Single((await api.ExchangeAsync("call", 0)).Events);
        var saved = Assert.Single(await api.GetHistoryAsync("task"));
        Assert.Equal("status", active.Kind);
        Assert.Equal("group", active.CallId);
        Assert.Equal(active.Kind, saved.Kind);
        Assert.Equal(active.CallId, saved.CallId);
        Assert.Equal(active.At, saved.At);
    }

    [Fact]
    public async Task DelegationPreservesTheSelectedModelAndConfirmedRepositoryBase()
    {
        using var peer = new Peer(HttpStatusCode.OK, """{"id":"call"}""")
        {
            More = new(["""{"ready":true,"closed":false,"events":[],"sessionId":"created"}"""])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSpeechClient(new CodeSessionsClient(http, peer, peer, peer));
        var access = new CodeCapabilities(true, 1, true, true, [], Model: "coder")
        {
            ReasoningEfforts = new() { ["coder"] = ["high"] }
        };
        var reason = CodeReasoning.Select(access, "coder", "high");
        var task = new CodeVoiceTask("local", "coder", reason, new(false, true), "team", new string('f', 40))
        {
            Delegation = "standard"
        };
        var call = await api.StartTaskCallAsync(task, new("qa", "live", "oak"));
        var body = JsonSerializer.Deserialize<JsonElement>(peer.Requests.Single().Body);
        Assert.True(body.GetProperty("delegate").GetBoolean());
        Assert.False(body.TryGetProperty("sessionId", out _));
        Assert.Equal("live", body.GetProperty("model").GetString());
        var payload = body.GetProperty("newTask");
        Assert.Equal("coder", payload.GetProperty("model").GetString());
        Assert.Equal("high", payload.GetProperty("reasoningEffort").GetString());
        Assert.Equal("team", payload.GetProperty("projectId").GetString());
        Assert.Equal("standard", payload.GetProperty("delegation").GetString());
        Assert.Equal(task.ExpectedBase, payload.GetProperty("expectedBase").GetString());
        Assert.True(payload.GetProperty("permissions").GetProperty("autoApprove").GetBoolean());
        Assert.False(payload.GetProperty("permissions").GetProperty("debug").GetBoolean());
        Assert.Equal("created", (await api.ExchangeAsync(call, 0)).SessionId);
    }

    [Fact]
    public async Task InvalidFramesNeverLeaveTheDeviceAndEmptyAudioCannotBePlayed()
    {
        using var peer = new Peer(HttpStatusCode.OK, """{"audio":"","mimeType":"audio/wav","parts":1}""");
        using var http = new HttpClient(peer);
        var api = new CodeSpeechClient(new CodeSessionsClient(http, peer, peer, peer));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ExchangeAsync("id", 0, new byte[24002]));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ExchangeAsync("id", 0, new byte[3]));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ExchangeAsync("id", 0, new byte[4], "hi"));
        Assert.Empty(peer.Requests);
        await Assert.ThrowsAsync<JsonException>(() => api.ReplayAsync("session", "clip"));
        Assert.Single(peer.Requests);
    }
}
