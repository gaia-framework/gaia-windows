using System.Net;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Tests;

public sealed class RunExecutionClientTests
{
    [Fact]
    public async Task PolicyExtension_PreservesNullOmissionRevisionIdentityAndUsesSeparateResume()
    {
        var requests = new List<(string Path, string? Body)>();
        var client = CreateClient(async request =>
        {
            Assert.Equal("token", request.Headers.Authorization?.Parameter);
            requests.Add((request.RequestUri!.AbsolutePath, request.Content == null ? null : await request.Content.ReadAsStringAsync()));
            return Json(request.RequestUri.AbsolutePath.EndsWith("/execution", StringComparison.Ordinal)
                ? "{\"runId\":\"run/id\",\"budgetRequired\":true,\"policyRevision\":3,\"consumedToolRounds\":10,\"settings\":{\"version\":1,\"durable\":true,\"maxToolCallRounds\":10}}"
                : request.RequestUri.AbsolutePath.EndsWith("/resume", StringComparison.Ordinal) ? "{\"runId\":\"run/id\",\"status\":\"queued\"}"
                : "{\"revision\":4,\"settings\":{\"version\":1,\"durable\":true,\"maxToolCallRounds\":null}}");
        });
        var status = await client.GetRunExecutionStatusAsync("run/id");
        Assert.True(status.BudgetRequired);
        Assert.Equal(3, status.PolicyRevision);
        var extension = new RunPolicyExtensionDto { IdempotencyKey = "same-operation", ExpectedRevision = 3,
            Limits = new() { ["maxToolCallRounds"] = null } };
        await client.ExtendExecutionPolicyAsync("run/id", extension);
        await client.ExtendExecutionPolicyAsync("run/id", extension);
        Assert.Equal(requests[1], requests[2]);
        using var body = JsonDocument.Parse(requests[1].Body!);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("limits").GetProperty("maxToolCallRounds").ValueKind);
        Assert.False(body.RootElement.GetProperty("limits").TryGetProperty("deadlineAt", out _));
        Assert.Equal("same-operation", body.RootElement.GetProperty("idempotencyKey").GetString());
        Assert.Equal(3, body.RootElement.GetProperty("expectedRevision").GetInt32());
        Assert.DoesNotContain(requests, request => request.Path.EndsWith("/resume", StringComparison.Ordinal));
        await client.ResumeInterruptedRunAsync("run/id");
        Assert.Equal("/runs/run%2Fid/resume", requests.Last().Path);
    }

    private static RunsClient CreateClient(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback)
        => new(new HttpClient(new Handler(callback)), new Endpoint(), new Token(), new Refresh());
    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => callback(request);
    }
    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test"; }
    private sealed class Token : IGaiaTokenProvider { public string? GetAccessToken() => "token"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler { public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null); }
}
