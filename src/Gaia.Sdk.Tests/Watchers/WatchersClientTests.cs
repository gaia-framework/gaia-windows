using Gaia.Sdk.Core;
using Gaia.Sdk.Watchers;
using System.Net;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Tests.Watchers;

public sealed class WatchersClientTests
{
    [Fact]
    public void RunReadsExposeWatcherProvenanceOnBothSdkSurfaces()
    {
        const string body = """
            {"id":"run","conversationId":"chat","triggerMessageId":"message","userId":"owner",
             "status":"completed","engineType":"native","createdAt":"2026-12-06T16:00:00Z","updatedAt":"2026-12-06T16:00:01Z",
             "origin":"watcher","watcherId":"watch","watcherCheckId":"check"}
            """;
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
        var native = System.Text.Json.JsonSerializer.Deserialize<Gaia.Sdk.Contracts.Dto.Chat.RunDto>(body, options)!;
        var wire = System.Text.Json.JsonSerializer.Deserialize<Gaia.Sdk.Protocol.Models.CoreRun>(body, options)!;

        Assert.Equal(("watcher", "watch", "check"), (native.Origin, native.WatcherId, native.WatcherCheckId));
        Assert.Equal(("watcher", "watch", "check"), (wire.Origin.Value, wire.WatcherId.Value, wire.WatcherCheckId.Value));
    }

    [Theory]
    [InlineData("list", "GET", "/watchers")]
    [InlineData("get", "GET", "/watchers/source%20id")]
    [InlineData("history", "GET", "/watchers/source%20id/checks")]
    [InlineData("create", "POST", "/watchers")]
    [InlineData("edit", "PATCH", "/watchers/source%20id")]
    [InlineData("pause", "POST", "/watchers/source%20id/pause")]
    [InlineData("resume", "POST", "/watchers/source%20id/resume")]
    [InlineData("delete", "DELETE", "/watchers/source%20id")]
    public async Task UsesTheAuthenticatedWatcherRoute(string action, string method, string route)
    {
        using var transport = new Handler(method, "/api/v1" + route);
        using var http = new HttpClient(transport);
        var client = new WatchersClient(http, new Endpoint(), new Token(), new Refresh());
        const string id = "source id";
        var token = CancellationToken.None;

        switch (action)
        {
            case "list": Assert.Empty(await client.ListAsync(token)); break;
            case "get": Assert.Equal(id, (await client.GetAsync(id, token)).Id); break;
            case "history": Assert.Empty(await client.HistoryAsync(id, token)); break;
            case "create": await client.SaveAsync(null, new JsonObject(), token); break;
            case "edit": await client.SaveAsync(id, new JsonObject(), token); break;
            case "pause": await client.PauseAsync(id, token); break;
            case "resume": await client.ResumeAsync(id, token); break;
            case "delete": await client.DeleteAsync(id, token); break;
        }

        Assert.Equal(1, transport.Calls);
    }

    private sealed class Handler(string method, string path) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Assert.Equal(method, request.Method.Method);
            Assert.Equal(path, request.RequestUri?.AbsolutePath);
            Assert.Equal("test-token", request.Headers.Authorization?.Parameter);
            var body = path.EndsWith("/checks", StringComparison.Ordinal) ? """{"checks":[]}""" : """{"watchers":[]}""";
            if (method == "GET" && path.EndsWith("/source%20id", StringComparison.Ordinal))
                body = """{"watcher":{"id":"source id","name":"Bench","instruction":"Report the reading","status":"active","observe":{"kind":"device_event"},"repeat":"ongoing"}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test/api/v1"; }
    private sealed class Token : IGaiaTokenProvider { public string GetAccessToken() => "test-token"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
