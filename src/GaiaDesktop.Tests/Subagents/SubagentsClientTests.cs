using System.Net;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Subagents;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Contracts.Models.Conversations;

namespace GaiaDesktop.Tests.Subagents;

public sealed class SubagentsClientTests
{
    [Fact]
    public async Task Spawn_RetainsOperationKeyAcrossAuthenticationRefresh()
    {
        var requests = new List<(string Path, string? Token, string Key, string Body)>();
        var client = CreateClient(async request =>
        {
            requests.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.Parameter,
                request.Headers.GetValues("Idempotency-Key").Single(), await request.Content!.ReadAsStringAsync()));
            return requests.Count == 1 ? new(HttpStatusCode.Unauthorized) : Json("{\"id\":\"worker\",\"state\":\"open\"}");
        });
        var input = new SpawnSubagentRequest { Name = "\uFEFF  File reviewer  \uFEFF", Task = "Inspect files" };
        var worker = await client.SpawnAsync("parent/id", input, "original-key");
        Assert.Equal("worker", worker.Id);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request => Assert.Equal("original-key", request.Key));
        Assert.All(requests, request => Assert.Equal("/runs/parent%2Fid/subagents", request.Path));
        Assert.Equal(requests[0].Body, requests[1].Body);
        Assert.Equal("token", requests[0].Token);
        Assert.Equal("renewed-token", requests[1].Token);
        Assert.Equal("Inspect files", JsonDocument.Parse(requests[0].Body).RootElement.GetProperty("task").GetString());
        Assert.Equal("File reviewer", JsonDocument.Parse(requests[0].Body).RootElement.GetProperty("name").GetString());
        Assert.Equal("\uFEFF  File reviewer  \uFEFF", input.Name);
    }

    [Theory]
    [InlineData("\u0085Reviewer")]
    [InlineData("Reviewer\u0085")]
    [InlineData("Reviewer\nSecond")]
    [InlineData("Reviewer\tSecond")]
    [InlineData("Reviewer\u2028Second")]
    [InlineData("Reviewer\u2029Second")]
    [InlineData("Reviewer\u0000Second")]
    [InlineData("\uFEFF \uFEFF")]
    public async Task SpawnRejectsInvalidNamesBeforeHttp(string name)
    {
        var requests = 0;
        var client = CreateClient(_ => { requests++; return Task.FromResult(Json("{}")); });
        await Assert.ThrowsAsync<ArgumentException>(() => client.SpawnAsync("parent", new() { Name = name, Task = "Inspect" }, "operation"));
        Assert.Equal(0, requests);
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public async Task SpawnNameLimitCountsUtf16CodeUnits(int emojiCount, bool valid)
    {
        var requests = 0;
        var client = CreateClient(_ => { requests++; return Task.FromResult(Json("{\"id\":\"worker\"}")); });
        var name = string.Concat(Enumerable.Repeat("🔎", emojiCount));
        if (valid) await client.SpawnAsync("parent", new() { Name = name, Task = "Inspect" }, "operation");
        else await Assert.ThrowsAsync<ArgumentException>(() => client.SpawnAsync("parent", new() { Name = name, Task = "Inspect" }, "operation"));
        Assert.Equal(valid ? 1 : 0, requests);
    }

    [Theory]
    [InlineData("{\"id\":\"worker\",\"name\":\"File reviewer 🔎\"}", "File reviewer 🔎")]
    [InlineData("{\"id\":\"worker\"}", null)]
    public async Task WorkerNameDeserializesWithoutBreakingLegacyResponses(string body, string? expected)
    {
        var client = CreateClient(_ => Task.FromResult(Json(body)));
        Assert.Equal(expected, (await client.GetAsync("worker")).Name);
    }

    [Fact]
    public async Task FollowUp_UsesOrdinaryRunAndCallerOperationIdentity()
    {
        var keys = new List<string>();
        var client = CreateClient(request =>
        {
            Assert.Equal("/subagents/worker%2Fid/runs", request.RequestUri!.PathAndQuery);
            keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            return Task.FromResult(Json("{\"id\":\"child-run\",\"conversationId\":\"child-chat\",\"status\":\"queued\"}"));
        });
        var request = new SubagentRunRequest { Content = [new() { Type = "text", Text = "Continue" }] };
        var first = await client.CreateRunAsync("worker/id", request, "same-operation");
        await client.CreateRunAsync("worker/id", request, "same-operation");
        Assert.Equal("child-run", first.Id);
        Assert.Equal("child-chat", first.ConversationId);
        Assert.Equal(["same-operation", "same-operation"], keys);
    }

    [Fact]
    public async Task Lists_EncodePaginationAndPreserveEnvelope()
    {
        var paths = new List<string>();
        var client = CreateClient(request =>
        {
            paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(Json("{\"subagents\":[],\"runs\":[],\"nextCursor\":\"next\"}"));
        });
        Assert.Equal("next", (await client.ListAsync("parent/id", "cursor/1", 20)).NextCursor);
        Assert.Equal("next", (await client.ListRunsAsync("worker/id", "cursor/1", 20)).NextCursor);
        await client.GetAsync("worker/id");
        await client.CloseAsync("worker/id");
        Assert.Equal(["/runs/parent%2Fid/subagents?limit=20&cursor=cursor%2F1", "/subagents/worker%2Fid/runs?limit=20&cursor=cursor%2F1", "/subagents/worker%2Fid", "/subagents/worker%2Fid/close"], paths);
    }

    [Fact]
    public async Task Conflict_RetainsApiErrorCode()
    {
        var client = CreateClient(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent("{\"code\":\"subagent_busy\",\"message\":\"A turn is already running\"}") }));
        var error = await Assert.ThrowsAsync<GaiaApiException>(() => client.CreateRunAsync("worker", new(), "operation"));
        Assert.Equal("subagent_busy", error.Code);
        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
    }

    [Fact]
    public void Delegation_PreservesLegacyOmissionAndExplicitOptOut()
    {
        var legacy = JsonSerializer.Serialize(new UpdateConversationParams { Id = "chat" }, GaiaJson.Options);
        var optedOut = JsonSerializer.Serialize(new UpdateConversationParams { Id = "chat", Delegation = new() { Enabled = false } }, GaiaJson.Options);
        Assert.DoesNotContain("delegation", legacy, StringComparison.Ordinal);
        Assert.Contains("\"delegation\":{\"enabled\":false}", optedOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunCreation_OmitsTheLegacySubagentHeader()
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/runs", request.RequestUri!.PathAndQuery);
            Assert.False(request.Headers.Contains("X-GAIA-Capabilities"));
            return Task.FromResult(Json("{\"runId\":\"parent\",\"conversationId\":\"chat\",\"status\":\"queued\"}"));
        }));
        var client = new Gaia.Sdk.Runs.RunsClient(http, new Endpoint(), new Token(), new Refresh());

        var run = await client.CreateRunAsync(new CreateRunRequestDto { ConversationId = "chat", Content = [new() { Type = "text", Text = "Hello" }] });

        Assert.Equal("parent", run.RunId);
    }

    private static SubagentsClient CreateClient(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) => new(new HttpClient(new Handler(callback)), new Endpoint(), new Token(), new Refresh());
    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => callback(request);
    }
    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test"; }
    private sealed class Token : IGaiaTokenProvider { public string? GetAccessToken() => "token"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler { public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("renewed-token"); }
}
