using System.Net;
using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;
using Wire = Gaia.Sdk.Protocol.Models;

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
        Assert.Null(snapshot.Team);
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
        Assert.Null(Assert.Single(page.Turns).Team);
        Assert.Equal("r2", page.NextBefore);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetConversationInspectionAsync(".."));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetConversationInspectionAsync("session", " "));
    }

    [Fact]
    public async Task TeamInspectionReadsOptionalEvidenceWithoutBoardContents()
    {
        var client = Client(request => request.RequestUri!.AbsolutePath.Contains("/conversations/", StringComparison.Ordinal)
            ? """
                {"conversationId":"c","usage":{},"childUsage":{},"models":[],"turns":[
                  {"runId":"r","createdAt":"2026-12-21T00:00:00Z","status":"running",
                   "usage":{"reservations":0,"missingTokenReports":0,"unpriced":0},
                   "team":{"status":"active","tasks":2,"accepted":1,"attempts":3,"objective":"private"}}]}
                """
            : """
                {"runId":"r","status":"running","createdAt":"2026-12-21T00:00:00Z",
                 "context":{},"timeline":[],"usage":{"reservations":0,"missingTokenReports":0,"unpriced":0},"gaps":[],
                 "team":{"status":"active","tasks":2,"accepted":1,"attempts":3,"partial":true,
                   "startedAt":"2026-12-21T00:00:00Z","peakConcurrentAttempts":1,
                   "allowances":[{"resource":"costMicroUnits","limit":9876543210,"used":1,"remaining":9876543209}],
                   "assignments":[{"key":"verify","role":"checker","state":"running","dependsOn":["calculate"],
                     "dependencyWaitMs":1000,"instructions":"private",
                     "reviews":[{"decision":"block","actor":"owner","decidedAt":"2026-12-21T00:00:00.110Z","reason":"private"},
                         {"decision":"block","actor":"lead","attempt":1,"decidedAt":"2026-12-21T00:00:01.010Z"},
                         {"decision":"revise","actor":"lead","attempt":1,"decidedAt":"2026-12-21T00:00:01.990Z"}],
                     "attempts":[
                       {"attempt":2,"childRunId":"retry","status":"running","pendingApproval":true,"worker":2,"role":"original",
                        "approvalWaitMs":0,"revisionRequested":true,"reason":"private","result":"private"}]}],
                   "messages":[{"senderRunId":"previous","recipientRunId":"retry","queuedAt":"2026-12-21T00:00:02Z",
                       "status":"pending","text":"private"}]}}
                """);

        var run = await client.GetRunInspectionAsync("r");
        var team = Assert.IsType<TeamInspection>(run.Team);
        var turn = Assert.Single((await client.GetConversationInspectionAsync("c")).Turns);
        var summary = Assert.IsType<TeamTurnSummary>(turn.Team);
        Assert.Equal(new TeamTurnSummary("active", 2, 1, 3), summary);
        Assert.Equal(summary.Attempts, team.Attempts);
        Assert.True(team.Partial);
        Assert.Null(team.FinishedAt);
        Assert.Equal(9876543209, Assert.Single(team.Allowances).Remaining);
        var assignment = Assert.Single(team.Assignments);
        Assert.Equal(1000, assignment.DependencyWaitMs);
        Assert.Equal(["block", "block", "revise"], assignment.Reviews!.Select(review => review.Decision));
        Assert.Null(assignment.Reviews![0].Attempt);
        Assert.Equal("owner", assignment.Reviews[0].Actor);
        Assert.Equal(990, assignment.Reviews[2].DecidedAt.Millisecond);
        var attempt = Assert.Single(assignment.Attempts);
        Assert.Equal(2, attempt.Worker);
        Assert.Equal("original", attempt.Role);
        Assert.Equal(0, attempt.ApprovalWaitMs);
        Assert.Null(attempt.ReviewWaitMs);
        Assert.True(attempt.PendingApproval);
        Assert.True(attempt.RevisionRequested);
        Assert.Null(Assert.Single(team.Messages).RetrievedAt);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(new { run, turn }, GaiaJson.Options));

        var wireRun = JsonSerializer.SerializeToElement(run, GaiaJson.Options).Deserialize<Wire.CoreRunInspection>();
        var wireTurn = JsonSerializer.SerializeToElement(turn, GaiaJson.Options).Deserialize<Wire.CoreConversationInspectionTurnsItem>();
        Assert.Equal("retry", wireRun?.Team?.Assignments[0].Attempts[0].ChildRunId);
        Assert.Equal(2, wireRun?.Team?.Assignments[0].Attempts[0].Worker);
        Assert.Equal("original", wireRun?.Team?.Assignments[0].Attempts[0].Role);
        Assert.Equal("owner", wireRun?.Team?.Assignments[0].Reviews?[0].Actor);
        Assert.Equal(1, wireRun?.Team?.Assignments[0].Reviews?[2].Attempt);
        Assert.Equal("revise", wireRun?.Team?.Assignments[0].Reviews?[2].Decision);
        Assert.Equal("pending", wireRun?.Team?.Messages[0].Status);
        Assert.Equal(3, wireTurn?.Team?.Attempts);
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
            "reasoning":"private","notes":["private"],"assignments":[{"key":"private","role":"private",
            "reviews":[{"actor":"private","reason":"private"}],"attempts":[{"worker":7,"role":"private","childRunId":"private"}]}],
            "tree":{"partial":false,"runId":"private","inputTokens":82,"outputTokens":14,"reportedCostMicroUnits":0}}}
            """);
        var sample = await client.GetRunEvaluationSampleAsync("r");
        var team = Assert.IsType<RunEvaluationTeam>(sample.Team);

        Assert.Equal("partial", team.Status);
        Assert.Equal((3, 2, 1, 4, 1), (team.Tasks, team.Accepted, team.Abandoned, team.Attempts, team.Retries));
        Assert.Equal((2, 3, 1), (team.Dependencies, team.Messages, team.Delivered));
        Assert.Equal(new RunEvaluationTreeUsage(false, 82, 14, 0), team.Tree);
        Assert.Equal("team_decide", Assert.Single(sample.Tools).Tool);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(sample, GaiaJson.Options));
        var wire = JsonSerializer.SerializeToElement(sample, GaiaJson.Options).Deserialize<Wire.GetRunEvaluationSampleResponse>();
        Assert.Equal(1, wire?.Team?.Retries);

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
