using System.Net;
using Gaia.Sdk.Conversations;
using Gaia.Sdk.Core;
using Gaia.Sdk.Runs;
using Gaia.Sdk.Subagents;
using GaiaDesktop.Services.Subagents;

namespace GaiaDesktop.Tests.Subagents;

public sealed class SubagentsServiceTests
{
    [Theory]
    [InlineData(200, """{"enabled":true,"presets":[]}""", true)]
    [InlineData(200, """{"enabled":false,"presets":[]}""", false)]
    [InlineData(200, "Malformed body", false)]
    [InlineData(404, "", false)]
    [InlineData(503, "", false)]
    public async Task LiveRequiresAnEnabledTeamProbe(int status, string body, bool expected)
    {
        var service = Create(request =>
        {
            Assert.Equal("/agent-teams", request.RequestUri!.PathAndQuery);
            return new((HttpStatusCode)status) { Content = new StringContent(body) };
        });
        Assert.Equal(expected, await service.SupportsAgentTeamsAsync());
    }

    [Fact]
    public async Task TeamDiscoveryAllowsLiveAfterTimeoutButHonorsCancellation()
    {
        var service = Create(_ => throw new TaskCanceledException());
        Assert.False(await service.SupportsAgentTeamsAsync());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SupportsAgentTeamsAsync(new(true)));
    }

    [Fact]
    public async Task DirectAnswersDoNotLeaveEmptyTeamCardsInHistory()
    {
        var service = Create(request => request.RequestUri!.AbsolutePath == "/runs"
            ? Json("""
                {"runs":[{"id":"active","conversationId":"chat","status":"running"},
                         {"id":"direct","conversationId":"chat","status":"completed"}]}
                """)
            : Json("""{"teamMode":true,"subagents":[]}"""));

        var activity = Assert.Single(await service.ListActivitiesAsync("chat"));
        Assert.True(activity.TeamMode);
        Assert.Equal("active", activity.ParentRun.Id);
    }

    [Fact]
    public async Task BoardsRemainDiscoverableWithNoWorkers()
    {
        var service = Create(request => request.RequestUri!.AbsolutePath == "/runs"
            ? Json("""{"runs":[{"id":"parent","conversationId":"chat","status":"running"}]}""")
            : Json("""{"team":{"objective":"Investigate","revision":2,"status":"active"},"subagents":[]}"""));
        var activity = Assert.Single(await service.ListActivitiesAsync("chat"));
        Assert.True(activity.TeamMode);
        Assert.Empty(activity.Workers);
        Assert.Equal("Investigate", activity.Team?.Objective);
    }

    [Fact]
    public async Task ActiveParentDiscoveryIncludesNewRunsBeforeTheyHaveWorkersAndRejectsForeignOrChildRuns()
    {
        var service = Create(request =>
        {
            Assert.Equal("/runs?conversationId=chat&limit=20", request.RequestUri!.PathAndQuery);
            return Json("{\"runs\":[{\"id\":\"foreign\",\"conversationId\":\"other\",\"status\":\"running\"},"
                + "{\"id\":\"child\",\"conversationId\":\"chat\",\"status\":\"running\",\"parentRunId\":\"root\"},"
                + "{\"id\":\"old\",\"conversationId\":\"chat\",\"status\":\"completed\"},"
                + "{\"id\":\"fresh\",\"conversationId\":\"chat\",\"status\":\"queued\"}]}");
        });
        Assert.Equal("fresh", await service.GetActiveParentRunIdAsync("chat"));
    }

    [Fact]
    public async Task RetainedWorkerParticipatesInLaterParentWithoutChangingItsOrigin()
    {
        var owner = "chat";
        var service = Create(request => request.RequestUri!.AbsolutePath == "/runs/later"
            ? Json("{\"id\":\"later\",\"conversationId\":\"chat\",\"status\":\"running\"}")
            : Json($"{{\"subagents\":[{{\"id\":\"child\",\"parentRunId\":\"origin\",\"parentConversationId\":\"{owner}\"}}]}}"));
        var activity = await service.GetActivityAsync("chat", "later");
        Assert.Equal("origin", Assert.Single(activity.Workers).ParentRunId);
        owner = "foreign";
        await Assert.ThrowsAsync<InvalidDataException>(() => service.GetActivityAsync("chat", "later"));
    }

    [Fact]
    public async Task RetriedFollowUpKeepsItsOriginalRequestingParent()
    {
        var attempts = 0;
        var service = Create(request =>
        {
            var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            Assert.Contains("\"parentRunId\":\"later\"", body);
            if (++attempts == 1) throw new HttpRequestException("Response lost");
            return Json("{\"id\":\"child-run\",\"conversationId\":\"child-chat\",\"parentRunId\":\"later\"}");
        });
        await Assert.ThrowsAsync<HttpRequestException>(() => service.FollowUpForParentAsync("child", "Continue", "key", "later"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.FollowUpForParentAsync("child", "Continue", "key", "newer"));
        var result = await service.FollowUpForParentAsync("child", "Continue", "key", "later");
        Assert.Equal("later", result.ParentRunId);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task CloseReturnsTheCanonicalResourceWithoutRequiringAnotherRead()
    {
        var service = Create(request =>
        {
            Assert.Equal("/subagents/worker/close", request.RequestUri!.AbsolutePath);
            return Json("{\"id\":\"worker\",\"parentRunId\":\"parent\",\"conversationId\":\"child\",\"state\":\"closed\",\"revision\":2}");
        });
        var closed = await service.CloseAsync("worker");
        Assert.Equal("closed", closed.State);
        Assert.Equal(2, closed.Revision);
        Assert.Null(closed.Assignment);
    }

    [Fact]
    public async Task PendingInstructionIsScopedToAuthorizationGenerationAndEndpoint()
    {
        var token = new Token(); var endpoint = new Endpoint();
        var http = new HttpClient(new Handler(_ => throw new HttpRequestException("Lost response")));
        var refresh = new Refresh();
        var service = new SubagentsService(new SubagentsClient(http, endpoint, token, refresh), new RunsClient(http, endpoint, token, refresh),
            new ConversationsClient(http, endpoint, token, refresh), token, endpoint);
        await Assert.ThrowsAsync<HttpRequestException>(() => service.FollowUpAsync("worker", "Private instruction", "first"));
        Assert.NotNull(service.GetPendingFollowUp("worker"));
        token.AuthorizationGeneration++;
        Assert.Null(service.GetPendingFollowUp("worker"));
        await Assert.ThrowsAsync<HttpRequestException>(() => service.FollowUpAsync("worker", "Other owner", "second"));
        endpoint.ApiBaseUrl = "https://other.test";
        Assert.Null(service.GetPendingFollowUp("worker"));
    }

    [Fact]
    public async Task CallActivityReadsOnlyTheExactAcceptedParentAndRejectsForeignOwnership()
    {
        var paths = new List<string>();
        var conversation = "call-chat";
        var service = Create(request =>
        {
            paths.Add(request.RequestUri!.PathAndQuery);
            return request.RequestUri.AbsolutePath == "/runs/accepted-parent"
                ? Json($"{{\"id\":\"accepted-parent\",\"conversationId\":\"{conversation}\",\"status\":\"running\"}}")
                : Json("{\"subagents\":[{\"id\":\"child\",\"parentRunId\":\"accepted-parent\"}]}");
        });
        var activity = await service.GetActivityAsync("call-chat", "accepted-parent");
        Assert.Single(activity.Workers);
        Assert.Equal(["/runs/accepted-parent", "/runs/accepted-parent/subagents?limit=100"], paths);
        paths.Clear();
        conversation = "selected-other-chat";
        await Assert.ThrowsAsync<InvalidDataException>(() => service.GetActivityAsync("call-chat", "accepted-parent"));
        Assert.Equal(["/runs/accepted-parent"], paths);
    }

    [Theory]
    [InlineData("completed", "requires_approval")]
    [InlineData("failed", "requires_approval")]
    [InlineData("cancelled", "requires_approval")]
    [InlineData("running", "requires_approval")]
    [InlineData("completed", "started")]
    [InlineData("failed", "started")]
    [InlineData("cancelled", "started")]
    [InlineData("running", "started")]
    public async Task DetailAnnotatesOnlyExactTerminalResultAndRecoveryTools(string status, string toolStatus)
    {
        var service = Create(request =>
        {
            object Tool() => new { type = "tool_invocation", status = toolStatus };
            var value = request.RequestUri!.AbsolutePath switch
            {
                "/subagents/child" => (object)new { id = "child", conversationId = "child-chat", latestRunId = "run" },
                "/subagents/child/runs" => new { runs = new[] {
                    new { id = "run", conversationId = "child-chat", status, resultMessageId = "saved" },
                    new { id = "foreign", conversationId = "other-chat", status, resultMessageId = "unmatched" } } },
                "/conversations/child-chat/messages" => new[] {
                    new { id = "saved", conversationId = "child-chat", role = "assistant", content = new[] { Tool() } },
                    new { id = "unmatched", conversationId = "child-chat", role = "assistant", content = new[] { Tool() } } },
                "/runs/run/recovery" => new { runId = "run", conversationId = "child-chat", status,
                    partialMessage = new { messageId = "partial", contentItems = new[] { Tool() } } },
                _ => throw new InvalidOperationException(request.RequestUri.PathAndQuery),
            };
            return Json(System.Text.Json.JsonSerializer.Serialize(value));
        });
        var detail = await service.GetDetailAsync("child");
        var expected = status == "running" ? null : status;
        var saved = Assert.Single(detail.Messages[0].Content);
        Assert.Equal(expected, saved.TerminalTaskStatus);
        Assert.Null(Assert.Single(detail.Messages[1].Content).TerminalTaskStatus);
        var partial = Assert.Single(detail.Recovery!.PartialMessage!.ContentItems!);
        Assert.Equal(expected, partial.TerminalTaskStatus);
        if (expected != null)
        {
            Assert.NotEqual("Needs approval", saved.ToolStatusLabel);
            Assert.NotEqual("Running", partial.ToolStatusLabel);
        }
    }

    [Theory]
    [InlineData("next-approval", "child-chat")]
    [InlineData("approval", "wrong-chat")]
    public async Task Approval_RechecksTheChildCheckpointAndConversation(string currentApproval, string currentConversation)
    {
        var requests = new List<string>();
        var service = Create(request =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return Json($"{{\"runId\":\"child-run\",\"conversationId\":\"{currentConversation}\",\"pendingApproval\":{{\"approvalRequestId\":\"{currentApproval}\",\"status\":\"pending\"}}}}");
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DecideApprovalAsync("child-run", "child-chat", "approval", true));
        Assert.Equal(["/runs/child-run/recovery"], requests);
    }

    [Fact]
    public async Task Approval_UsesTheExactCanonicalChildApprovalRoute()
    {
        var requests = new List<string>();
        var service = Create(request =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return Json("{\"runId\":\"child-run\",\"conversationId\":\"child-chat\",\"pendingApproval\":{\"approvalRequestId\":\"approval\",\"status\":\"pending\"}}");
        });
        await service.DecideApprovalAsync("child-run", "child-chat", "approval", true);
        Assert.Equal(["/runs/child-run/recovery", "/runs/child-run/approvals/approval/approve"], requests);
    }

    [Theory]
    [InlineData("completed", 1)]
    [InlineData("running", 2)]
    public async Task Discovery_ReusesSettledEmptyParentsButRequeriesActiveParents(string status, int expectedLookups)
    {
        var lookups = 0;
        var service = Create(request => request.RequestUri!.AbsolutePath == "/runs"
            ? Json($"{{\"runs\":[{{\"id\":\"parent\",\"conversationId\":\"chat\",\"status\":\"{status}\"}}]}}")
            : Count());
        HttpResponseMessage Count() { lookups++; return Json("{\"subagents\":[]}"); }
        await service.ListActivitiesAsync("chat");
        await service.ListActivitiesAsync("chat");
        Assert.Equal(expectedLookups, lookups);
    }

    [Fact]
    public async Task Discovery_DoesNotReusePriorAccountCache()
    {
        var lookups = 0;
        var token = new Token();
        var service = Create(request => request.RequestUri!.AbsolutePath == "/runs"
            ? Json("{\"runs\":[{\"id\":\"parent\",\"conversationId\":\"chat\",\"status\":\"completed\"}]}")
            : Count(), token);
        HttpResponseMessage Count() { lookups++; return Json("{\"subagents\":[]}"); }
        await service.ListActivitiesAsync("chat");
        token.AuthorizationGeneration++;
        await service.ListActivitiesAsync("chat");
        Assert.Equal(2, lookups);
    }

    [Fact]
    public async Task Watch_RechecksCheckpointsAndStopsAtTheChildApproval()
    {
        var service = Create(request =>
        {
            Assert.Equal("/runs/child/events?after=7", request.RequestUri!.PathAndQuery);
            return new(HttpStatusCode.OK) { Content = new StringContent("event: run.started\ndata: {}\n\nevent: message.delta\ndata: {}\n\nevent: message.completed\ndata: {}\n\nevent: approval.required\ndata: {}\n\nevent: run.completed\ndata: {}\n\n") };
        });
        var refreshes = 0;
        await service.WatchRunAsync("child", 7, () => { refreshes++; return Task.CompletedTask; });
        Assert.Equal(3, refreshes);
    }

    [Theory]
    [InlineData("run.completed")]
    [InlineData("approval.required")]
    public async Task WatchDoesNotTreatVisiblePayloadTextAsAnSseEvent(string literalEvent)
    {
        var service = Create(_ => new(HttpStatusCode.OK) { Content = new StringContent(
            $"event: message.delta\ndata: {{\"text\":\"event: {literalEvent}\"}}\n\nevent:message.completed\ndata: {{}}\n\nevent:run.completed\ndata: {{}}\n\n") });
        var refreshes = 0;
        await service.WatchRunAsync("child", 0, () => { refreshes++; return Task.CompletedTask; });
        Assert.Equal(2, refreshes);
    }

    [Fact]
    public async Task Discovery_FiltersSubagentParentsBeforeTheHistoryLimit()
    {
        var requests = new List<string>();
        var service = Create(request =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return Json("{\"runs\":[]}");
        });
        Assert.Empty(await service.ListActivitiesAsync("chat"));
        Assert.Equal(["/runs?conversationId=chat&limit=200&hasSubagents=true"], requests);
    }

    private static SubagentsService Create(Func<HttpRequestMessage, HttpResponseMessage> callback, Token? suppliedToken = null)
    {
        var http = new HttpClient(new Handler(callback));
        var endpoint = new Endpoint(); var token = suppliedToken ?? new Token(); var refresh = new Refresh();
        return new(new SubagentsClient(http, endpoint, token, refresh), new RunsClient(http, endpoint, token, refresh),
            new ConversationsClient(http, endpoint, token, refresh), token, endpoint, new AgentTeamsClient(http, endpoint, token, refresh));
    }
    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(callback(request));
    }
    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl { get; set; } = "https://gaia.test"; }
    private sealed class Token : IGaiaTokenProvider, IGaiaAuthorizationNotifications
    {
        public string? GetAccessToken() => "token";
        public long AuthorizationGeneration { get; set; } = 1;
        public event Action? AuthorizationChanged { add { } remove { } }
    }
    private sealed class Refresh : IGaiaAuthRefreshHandler { public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>("token"); }
}
