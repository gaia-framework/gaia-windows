using System.Net;
using System.Text;
using System.Text.Json;
using Gaia.Sdk.Computers;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Computers;

public sealed class WorkspaceGuiClientTests
{
    private static readonly DesktopView View = new("view", 3, "run");

    [Fact]
    public async Task InputAndRecoveryUseTheSameIdentityAndExposeTheNewRevision()
    {
        var id = Guid.NewGuid();
        var input = DesktopInput.Type("hello");
        var paths = new List<string>();
        using var http = new HttpClient(new Handler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            paths.Add(path);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(id, body.RootElement.GetProperty("operationId").GetGuid());
            Assert.Equal("view", body.RootElement.GetProperty("viewId").GetString());
            Assert.Equal("hello", body.RootElement.GetProperty("input").GetProperty("payload").GetProperty("text").GetString());
            if (path.EndsWith("/result", StringComparison.Ordinal))
            {
                Assert.False(body.RootElement.TryGetProperty("cancelIfUndelivered", out _));
                Assert.Equal("operation", body.RootElement.GetProperty("source").GetString());
                Assert.Equal(4, body.RootElement.GetProperty("epoch").GetInt32());
            }
            var response = Json("""{"commandId":"command","action":"gui_type","success":true}""");
            response.Headers.Add("X-GAIA-Control-Revision", "8");
            return response;
        }));
        var client = Client(http);

        Assert.Equal(8, (await client.InputAsync("guest", View, 7, id, input)).ControlRevision);
        await client.ResultAsync("guest", new OriginalDesktopInput("view", 3, "run", 4, id, input));
        Assert.Equal(["/api/v1/workspaces/runs/guest/gui/input", "/api/v1/workspaces/runs/guest/gui/input/result"], paths);
    }

    [Fact]
    public async Task FirstTakeoverSendsExplicitNullRevision()
    {
        using var http = new HttpClient(new Handler(async request =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("expectedRevision").ValueKind);
            return Json("""{"workspaceId":"guest","parentRunId":"run","generation":3,"control":null}""");
        }));
        Assert.Null((await Client(http).ControlAsync("guest", View, null, "human")).Control);
    }

    [Theory]
    [InlineData("application/vnd.gaia.vp8; fps=30; cursor=local", true)]
    [InlineData("application/vnd.gaia.vp8; fps=12; cursor=local", false)]
    [InlineData("application/vnd.gaia.vp8; fps=30; fps=30; cursor=local", false)]
    [InlineData("application/vnd.gaia.vp8; fps=30", false)]
    public async Task HttpsHonorsTheNegotiatedFrameRateAndCursor(string contentType, bool accepted)
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Contains("fps=30", request.Headers.Accept.ToString());
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([42]) };
            response.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
            return Task.FromResult(response);
        }));
        if (!accepted)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => Client(http).OpenVideoAsync("guest", View, 30, true));
            return;
        }
        using var session = await Client(http).OpenVideoAsync("guest", View, 30, true);
        Assert.Equal(42, session.Frames!.ReadByte());
        Assert.Null(session.Grant);
    }

    [Theory]
    [InlineData("wss://qa.example.test", true)]
    [InlineData("ws://qa.example.test", false)]
    [InlineData("wss://user@qa.example.test", false)]
    public async Task RoomGrantIsScopedToTheControlStream(string url, bool accepted)
    {
        var grant = new { type = "session", url, token = "qa", room = "room", identity = "viewer",
            publisherIdentity = "guest", trackName = "desktop", frameRate = 60, localCursor = false };
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(grant) + "\n{\"type\":\"heartbeat\"}\n",
                Encoding.UTF8, "application/vnd.gaia.livekit+ndjson"),
        })));
        if (!accepted)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => Client(http).OpenVideoAsync("guest", View, 60));
            return;
        }
        using var session = await Client(http).OpenVideoAsync("guest", View, 60);
        Assert.Equal("room", session.Grant!.Room);
        Assert.True(session.AuthorizationEnded.IsCancellationRequested);
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static WorkspaceGuiClient Client(HttpClient http)
    {
        var authority = new Authority();
        return new WorkspaceGuiClient(http, authority, authority, authority);
    }

    private sealed class Authority : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://gaia.example.test/api/v1";
        public string GetAccessToken() => "qa";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> route) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("qa", request.Headers.Authorization?.Parameter);
            return route(request);
        }
    }
}
