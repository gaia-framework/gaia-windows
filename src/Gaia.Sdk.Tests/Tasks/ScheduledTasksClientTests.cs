using Gaia.Sdk.Core;
using Gaia.Sdk.Tasks;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Tests.Tasks;

public sealed class ScheduledTasksClientTests
{
    [Theory]
    [InlineData("list", "GET", "/api/v1/tasks")]
    [InlineData("get", "GET", "/api/v1/tasks/task%20id")]
    [InlineData("create", "POST", "/api/v1/tasks")]
    [InlineData("update", "PUT", "/api/v1/tasks/task%20id")]
    [InlineData("pause", "POST", "/api/v1/tasks/task%20id/pause")]
    [InlineData("resume", "POST", "/api/v1/tasks/task%20id/resume")]
    [InlineData("cancel", "POST", "/api/v1/tasks/task%20id/cancel")]
    [InlineData("delete", "DELETE", "/api/v1/tasks/task%20id")]
    [InlineData("history", "GET", "/api/v1/tasks/task%20id/executions")]
    public async Task UsesAuthenticatedExistingRoutes(string operation, string method, string path)
    {
        HttpRequestMessage? captured = null;
        string? body = null;
        using var handler = new Handler(async (request, cancellation) =>
        {
            captured = request;
            body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellation);
            var json = operation is "list" or "history" ? "[]" : """{"id":"task-1","userId":"owner","status":"active","executionMode":"run","conversationRoutingPolicy":"dedicated_conversation","schedule":{"timezone":"UTC"},"payload":{}}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        });
        using var http = new HttpClient(handler);
        var client = new ScheduledTasksClient(http, new Endpoint(), new Token(), new Refresh());
        var payload = new JsonObject { ["payload"] = new JsonObject { ["kind"] = "message" } };

        await (operation switch
        {
            "list" => client.ListAsync(),
            "get" => client.GetAsync("task id"),
            "create" => client.CreateAsync(payload),
            "update" => client.UpdateAsync("task id", payload),
            "pause" => client.PauseAsync("task id"),
            "resume" => client.ResumeAsync("task id"),
            "cancel" => client.CancelAsync("task id"),
            "delete" => client.DeleteAsync("task id"),
            _ => client.ListExecutionsAsync("task id"),
        });

        Assert.Equal(method, captured?.Method.Method);
        Assert.Equal(path, captured?.RequestUri?.AbsolutePath);
        Assert.Equal("test-token", captured?.Headers.Authorization?.Parameter);
        if (operation is "create" or "update") Assert.True(JsonNode.DeepEquals(payload, JsonNode.Parse(body!)));
        else Assert.Null(body);
    }

    [Fact]
    public async Task ServerErrorsDoNotRetryTaskCreation()
    {
        var calls = 0;
        using var handler = new Handler((_, _) =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("""{"error":"Scheduler unavailable"}"""),
            });
        });
        using var http = new HttpClient(handler);
        var client = new ScheduledTasksClient(http, new Endpoint(), new Token(), new Refresh());

        await Assert.ThrowsAsync<GaiaApiException>(() => client.CreateAsync(new JsonObject()));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CancellationReachesTransport()
    {
        using var cancellation = new CancellationTokenSource();
        using var handler = new Handler(async (_, token) =>
        {
            await cancellation.CancelAsync();
            token.ThrowIfCancellationRequested();
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        var client = new ScheduledTasksClient(http, new Endpoint(), new Token(), new Refresh());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ListAsync(cancellation.Token));
    }

    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test/api/v1"; }
    private sealed class Token : IGaiaTokenProvider { public string? GetAccessToken() => "test-token"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
}
