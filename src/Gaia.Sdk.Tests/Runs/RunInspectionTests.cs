using System.Net;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;

namespace Gaia.Sdk.Tests.Runs;

public sealed class RunInspectionTests
{
    [Fact]
    public async Task InspectionEscapesIdentifierAndToleratesSparseHistoricResponses()
    {
        var client = Client(request =>
        {
            Assert.Equal("/api/v1/runs/run%2Fid/inspection", request.RequestUri!.AbsolutePath);
            Assert.Equal("token", request.Headers.Authorization?.Parameter);
            return """
                {
                  "runId":"run/id","status":"completed","createdAt":"2026-12-21T00:00:00Z",
                  "context":{},"usage":{"reservations":1,"missingTokenReports":1,"unpriced":1},
                  "timeline":[{"kind":"future_kind","at":"2026-12-21T00:00:00Z"}],"gaps":["records_limited"]
                }
                """;
        });

        var snapshot = await client.GetRunInspectionAsync("run/id");

        Assert.False(snapshot.FeedbackEnabled);
        Assert.Null(snapshot.Diagnostics);
        Assert.Null(snapshot.Usage.OutputTokens);
        Assert.Equal("future_kind", Assert.Single(snapshot.Timeline).Kind);
    }

    [Fact]
    public async Task SampleCannotRoundTripFieldsOutsideTheExportContract()
    {
        var client = Client(request =>
        {
            Assert.Equal("/api/v1/runs/r/inspection/sample", request.RequestUri!.AbsolutePath);
            return """
                {
                  "version":1,"status":"completed","partial":false,
                  "runId":"private-id","prompt":"private-prompt","feedback":{"note":"private-note"},
                  "tools":[{"tool":"custom_1","status":"completed","result":"private-output"}],
                  "approvals":["approved"],"children":["completed"]
                }
                """;
        });

        var sample = await client.GetRunEvaluationSampleAsync("r");

        Assert.Equal("custom_1", Assert.Single(sample.Tools).Tool);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(sample, GaiaJson.Options));
    }

    [Fact]
    public async Task FeedbackAndExperienceAreAuthenticatedAndLimitedToClosedFields()
    {
        var requests = new List<(string Path, string Body)>();
        var handler = new Handler(async request =>
        {
            Assert.Equal("token", request.Headers.Authorization?.Parameter);
            Assert.Equal(HttpMethod.Post, request.Method);
            requests.Add((request.RequestUri!.AbsolutePath, await request.Content!.ReadAsStringAsync()));
            return """{"ok":true}""";
        });
        var client = new RunsClient(new HttpClient(handler), new Endpoint(), new Token(), new Refresh());

        await client.SubmitRunFeedbackAsync("id", new("negative", "slow"));
        await client.ReportRunExperienceAsync("windows", [new("first_activity", 0)]);

        Assert.Equal(("/api/v1/runs/id/feedback", """{"rating":"negative","reason":"slow"}"""), requests[0]);
        Assert.Equal(("/api/v1/runs/experience", """{"platform":"windows","samples":[{"stage":"first_activity","durationMs":0}]}"""), requests[1]);

        await Assert.ThrowsAsync<ArgumentException>(() => client.SubmitRunFeedbackAsync("id", new("negative", "free text")));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SubmitRunFeedbackAsync("id", new("positive", "slow")));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReportRunExperienceAsync("windows", [new("custom", 1)]));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReportRunExperienceAsync("windows", [new("first_text", -1)]));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReportRunExperienceAsync("windows", Enumerable.Repeat(new RunExperienceSample("first_text", 1), 25).ToList()));
        Assert.Equal(2, requests.Count);
    }

    [Fact]
    public async Task EndpointSwitchDropsInFlightInspection()
    {
        var endpoint = new Endpoint();
        var client = Client(_ =>
        {
            endpoint.ApiBaseUrl = "https://other.test/api/v1";
            return "{}";
        }, endpoint);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetRunInspectionAsync("r"));
    }

    private static RunsClient Client(Func<HttpRequestMessage, string> callback, Endpoint? endpoint = null)
        => new(new HttpClient(new Handler(request => Task.FromResult(callback(request)))), endpoint ?? new Endpoint(), new Token(), new Refresh());

    private sealed class Handler(Func<HttpRequestMessage, Task<string>> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => new(HttpStatusCode.OK) { Content = new StringContent(await respond(request)) };
    }

    private sealed class Endpoint : IGaiaEndpointProvider
    {
        public string ApiBaseUrl { get; set; } = "https://gaia.test/api/v1";
    }

    private sealed class Token : IGaiaTokenProvider
    {
        public string GetAccessToken() => "token";
    }

    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
