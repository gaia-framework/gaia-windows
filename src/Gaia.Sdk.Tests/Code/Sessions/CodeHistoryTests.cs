using Gaia.Sdk.Code;
using System.Net;
using System.Text.Json;

namespace Gaia.Sdk.Tests.Code;

public sealed partial class CodeSessionsClientTests
{
    [Fact]
    public async Task LoadsHistoryInBothDirectionsAndEscapesOpaqueVoiceCursors()
    {
        const string page = """
            {"historyStart":49999,"historyTotal":100000,"history":[{"prompt":"hello","summary":"world"}]}
            """;
        using var peer = new Peer(HttpStatusCode.OK, page)
        {
            More = new([page, """{"messages":[],"before":"cursor+1&?"}""", """{"messages":[]}"""])
        };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);
        var speech = new CodeSpeechClient(api);

        Assert.Equal("hello", Assert.Single((await api.GetHistoryPageAsync("code", before: 50000)).History).Prompt);
        Assert.Equal(100000, (await api.GetHistoryPageAsync("code", start: 49999)).HistoryTotal);
        var saved = await speech.GetHistoryPageAsync("code");
        Assert.Null((await speech.GetHistoryPageAsync("code", saved.Before)).Before);
        Assert.Equal([
            "/api/v1/code/sessions/code/history?before=50000",
            "/api/v1/code/sessions/code/history?start=49999",
            "/api/v1/code/voice/history?sessionId=code&limit=80",
            "/api/v1/code/voice/history?sessionId=code&limit=80&before=cursor%2B1%26%3F"
        ], peer.Requests.Select(request => request.Path));
    }

    [Fact]
    public async Task RejectsEmptyPagesWithinHistoryButAllowsTheEndPosition()
    {
        const string empty = """{"historyStart":1,"historyTotal":9,"history":[]}""";
        const string end = """{"historyStart":9,"historyTotal":9,"history":[]}""";
        using var peer = new Peer(HttpStatusCode.OK, empty) { More = new([empty, end]) };
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);

        await Assert.ThrowsAsync<JsonException>(() => api.GetHistoryPageAsync("code", before: 1));
        await Assert.ThrowsAsync<JsonException>(() => api.GetHistoryPageAsync("code", start: 1));
        Assert.Empty((await api.GetHistoryPageAsync("code", start: 9)).History);
    }

    [Fact]
    public async Task RefusesAmbiguousRequestsAndUnrelatedPages()
    {
        using var peer = new Peer(HttpStatusCode.OK, """{"historyStart":1,"historyTotal":9,"history":[]}""");
        using var http = new HttpClient(peer);
        var api = new CodeSessionsClient(http, peer, peer, peer);

        await Assert.ThrowsAsync<ArgumentException>(() => api.GetHistoryPageAsync("code", start: -1));
        await Assert.ThrowsAsync<ArgumentException>(() => api.GetHistoryPageAsync("code", start: 0, before: 2));
        await Assert.ThrowsAsync<JsonException>(() => api.GetHistoryPageAsync("code", start: 0));
        Assert.Single(peer.Requests);
    }
}
