using Gaia.Sdk.Computers;
using Gaia.Sdk.Core;
using System.Net;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Tests.Computers;

public sealed class ComputersClientTests
{
    [Theory]
    [InlineData("ready", "offline", "offline", false)]
    [InlineData("recovery_required", "revoked", "revoked", false)]
    [InlineData("ready", null, "ready", true)]
    public void ReadsCurrentAvailabilityFromEachResponse(string status, string? reason, string expected, bool selectable)
    {
        var json = new JsonObject { ["id"] = "qa", ["status"] = status };
        if (reason is not null)
        {
            json["executionAvailability"] = "recovery_required";
            json["executionUnavailableReason"] = reason;
        }
        var computer = System.Text.Json.JsonSerializer.Deserialize<Computer>(json,
            System.Text.Json.JsonSerializerOptions.Web)!;
        Assert.Equal(expected, computer.DisplayState);
        Assert.Equal(selectable, computer.CanSelect);
    }

    [Fact]
    public async Task ClearingAConversationPreferenceSendsExplicitNull()
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var authority = new FixtureAuthority();
        var client = new ComputersClient(http, authority, authority, authority);

        await client.SetPreferenceAsync(null, "conversation", CancellationToken.None);

        Assert.Equal(HttpMethod.Put, handler.Method);
        Assert.Equal("/api/v1/computers/preference", handler.Path);
        Assert.True(handler.Body!.ContainsKey("computerId"));
        Assert.Null(handler.Body["computerId"]);
        Assert.Equal("conversation", handler.Body["conversationId"]!.GetValue<string>());
        Assert.Equal("fixture-token", handler.Bearer);
    }

    [Fact]
    public async Task LifecycleRequestPreservesTheSuppliedOperationId()
    {
        using var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var authority = new FixtureAuthority();
        var client = new ComputersClient(http, authority, authority, authority);
        var id = Guid.NewGuid();

        await client.OperateAsync("computer", "start", id, CancellationToken.None);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/api/v1/computers/computer/operations", handler.Path);
        Assert.Equal(id, handler.Body!["operationId"]!.GetValue<Guid>());
    }

    [Fact]
    public async Task FindsChatDesktopOnLaterComputerAndWorkspacePages()
    {
        using var handler = new PagingHandler();
        using var http = new HttpClient(handler);
        var authority = new FixtureAuthority();
        var client = new ComputersClient(http, authority, authority, authority);

        Assert.Equal("desktop", await client.FindDesktopAsync("chat"));
        Assert.Equal(5, handler.Requests);
    }

    private sealed class PagingHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var body = request.RequestUri!.PathAndQuery switch
            {
                "/api/v1/computers?limit=50&conversationId=chat" =>
                    """{"computers":[{"id":"first"}],"defaultComputerId":"first","nextCursor":"next"}""",
                "/api/v1/computers/first/workspaces?limit=50" => """{"workspaces":[]}""",
                "/api/v1/computers?limit=50&cursor=next&conversationId=chat" =>
                    """{"computers":[{"id":"first"},{"id":"second"}]}""",
                "/api/v1/computers/second/workspaces?limit=50" =>
                    """{"workspaces":[{"id":"skip","conversationId":"other","status":"running","durable":true}],"nextCursor":"older"}""",
                "/api/v1/computers/second/workspaces?limit=50&cursor=older" =>
                    """{"workspaces":[{"id":"desktop","conversationId":"chat","status":"running","durable":true}]}""",
                _ => throw new InvalidOperationException("Unexpected inventory or workspace request."),
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Path { get; private set; }
        public string? Bearer { get; private set; }
        public JsonObject? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            Bearer = request.Headers.Authorization?.Parameter;
            Body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":"computer"}""", System.Text.Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class FixtureAuthority : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://gaia.example.test/api/v1";
        public string GetAccessToken() => "fixture-token";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
