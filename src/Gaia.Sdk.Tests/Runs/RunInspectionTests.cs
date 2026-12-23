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
        Assert.Null(snapshot.Versions);
        Assert.Null(snapshot.Diagnostics);
        Assert.Null(snapshot.Usage.OutputTokens);
        Assert.Equal("future_kind", Assert.Single(snapshot.Timeline).Kind);
    }

    [Fact]
    public async Task ConversationEscapesOwnerIdentifiersAndKeepsVersionsAndChildCosts()
    {
        var client = Client(request =>
        {
            Assert.Equal("/api/v1/runs/conversations/session%2Fone/inspection?before=run%26one", request.RequestUri!.PathAndQuery);
            Assert.Equal("token", request.Headers.Authorization?.Parameter);
            return """
                {
                  "conversationId":"session/one","partial":true,"nextBefore":"r2",
                  "usage":{"reportedCostMicroUnits":8},"childUsage":{"reportedCostMicroUnits":3},
                  "models":[{"model":"demo","usage":{"estimatedCostMicroUnits":0}}],
                  "childRuns":1,"toolCalls":3,"modelSwitches":0,
                  "turns":[{"runId":"r2","status":"completed","createdAt":"2026-12-21T00:00:00Z",
                    "toolCalls":3,"childRuns":1,"usage":{},"versions":{"instructions":"rev-1"}}]
                }
                """;
        });

        var page = await client.GetConversationInspectionAsync("session/one", "run&one");
        Assert.True(page.Partial);
        Assert.Equal(8, page.Usage.ReportedCostMicroUnits);
        Assert.Equal(3, page.ChildUsage.ReportedCostMicroUnits);
        Assert.Equal(0, Assert.Single(page.Models).Usage.EstimatedCostMicroUnits);
        Assert.Equal("rev-1", Assert.Single(page.Turns).Versions?.Instructions);
        Assert.Equal("r2", page.NextBefore);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetConversationInspectionAsync(".."));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetConversationInspectionAsync("session", " "));
    }

    [Fact]
    public async Task CoverageUsesOnlyUniqueBoundedCountsAndOptedInBatchesKeepAnEmptyArray()
    {
        var bodies = new List<string>();
        var handler = new Handler(async request =>
        {
            Assert.Equal("token", request.Headers.Authorization?.Parameter);
            Assert.Equal("/api/v1/runs/experience", request.RequestUri!.AbsolutePath);
            bodies.Add(await request.Content!.ReadAsStringAsync());
            return """{"ok":true}""";
        });
        var client = new RunsClient(new HttpClient(handler), new Endpoint(), new Token(), new Refresh());
        var start = new RunExperienceCoverage("first_text", "started", 2);
        var sample = new RunExperienceSample("first_text", 14);

        await client.ReportRunExperienceBatchAsync("windows", [], [start]);
        await client.ReportRunExperienceBatchAsync("windows", [sample], []);
        Assert.Equal("""{"platform":"windows","samples":[],"coverage":[{"stage":"first_text","outcome":"started","count":2}]}""", bodies[0]);
        Assert.Equal("""{"platform":"windows","samples":[{"stage":"first_text","durationMs":14}],"coverage":[]}""", bodies[1]);

        foreach (var invalid in new[]
        {
            start with { Stage = "private" }, start with { Outcome = "received" },
            start with { Count = 0 }, start with { Count = 1_000_001 },
        })
            await Assert.ThrowsAsync<ArgumentException>(() => client.ReportRunExperienceBatchAsync("windows", [], [invalid]));

        await Assert.ThrowsAsync<ArgumentException>(() => client.ReportRunExperienceBatchAsync("windows", [], [start, start]));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ReportRunExperienceBatchAsync("windows", [], []));
        Assert.Equal(2, bodies.Count);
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

        Assert.Null(sample.Team);
        Assert.Equal("custom_1", Assert.Single(sample.Tools).Tool);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(sample, GaiaJson.Options));
    }

    [Fact]
    public async Task TeamEvaluationExportsOnlyReviewedCountsAndOptionalUsage()
    {
        var client = Client(_ => """
            {"version":1,"status":"completed","partial":false,"prompt":"private","approvals":[],"children":[],
            "tools":[{"tool":"team_decide","status":"completed","input":"private"}],
            "team":{"status":"partial","tasks":3,"accepted":2,"abandoned":1,"attempts":4,"retries":1,
            "dependencies":2,"messages":3,"delivered":1,"taskDescriptions":["private"],"findings":["private"],
            "reasoning":"private","notes":["private"],"tree":{"partial":false,"runId":"private","inputTokens":82,"outputTokens":14,"reportedCostMicroUnits":0}}}
            """);
        var sample = await client.GetRunEvaluationSampleAsync("r");
        var team = Assert.IsType<RunEvaluationTeam>(sample.Team);

        Assert.Equal("partial", team.Status);
        Assert.Equal((3, 2, 1, 4, 1), (team.Tasks, team.Accepted, team.Abandoned, team.Attempts, team.Retries));
        Assert.Equal((2, 3, 1), (team.Dependencies, team.Messages, team.Delivered));
        Assert.Equal(new RunEvaluationTreeUsage(false, 82, 14, 0), team.Tree);
        Assert.Equal("team_decide", Assert.Single(sample.Tools).Tool);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(sample, GaiaJson.Options));

        var usage = JsonSerializer.Deserialize<RunEvaluationTreeUsage>("""{"partial":true}""", GaiaJson.Options);
        Assert.Equal(new RunEvaluationTreeUsage(true), usage);
        Assert.Equal("""{"partial":true}""", JsonSerializer.Serialize(usage, GaiaJson.Options));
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
