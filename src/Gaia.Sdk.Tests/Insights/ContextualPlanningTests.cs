using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Conversations;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;
using Gaia.Sdk.Protocol.Models;

namespace Gaia.Sdk.Tests.Insights;

public sealed class ContextualPlanningTests
{
    private const string Goal = "72fd3fb4-0000-4000-8000-000000000001";
    private const string Project = "72fd3fb4-0000-4000-8000-000000000002";
    private const string Assistant = "72fd3fb4-0000-4000-8000-000000000003";

    [Fact]
    public async Task WorkUpdatesAreOptionalOnCreateAndPatchAndPreservedOnRead()
    {
        using var server = new Server();
        using var http = new HttpClient(server);
        var chats = new ConversationsClient(http, server, server, server);
        await chats.CreateConversationAsync(new() { Title = "Default" });
        Assert.False(server.Body.TryGetProperty("workUpdates", out _));
        var chat = await chats.CreateConversationAsync(new() { Title = "Movies", Fresh = false, WorkUpdates = "on_request" });
        Assert.Equal("on_request", server.Body.GetProperty("workUpdates").GetString());
        Assert.Equal("on_request", ConversationDto.FromConversation(chat!).WorkUpdates);
        await chats.UpdateConversationAsync(new() { Id = "chat", Title = "Movies" });
        Assert.False(server.Body.TryGetProperty("workUpdates", out _));
        await chats.UpdateConversationAsync(new() { Id = "chat", WorkUpdates = "inherit" });
        Assert.Single(server.Body.EnumerateObject());
        Assert.Equal("inherit", server.Body.GetProperty("workUpdates").GetString());
        await Assert.ThrowsAsync<ArgumentException>(() => chats.UpdateConversationAsync(new() { Id = "chat", WorkUpdates = "other" }));
    }

    [Fact]
    public async Task AllScenarioShapesPreserveScopeAndSendOnlyTheHypotheticalChange()
    {
        using var server = new Server();
        using var http = new HttpClient(server);
        var client = new InsightsClient(http, server, server, server);
        var date = DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(-5));
        var options = new Dictionary<string, InsightScenario>
        {
            ["target"] = new InsightScenario.Target(date),
            ["delay_start"] = new InsightScenario.DelayStart(date),
            ["busy"] = new InsightScenario.Busy(date, date.AddHours(1)),
            ["effort"] = new InsightScenario.Effort(1, 15),
            ["dependency"] = new InsightScenario.Dependency(date),
            ["prioritize"] = new InsightScenario.Prioritize(Project)
        };

        foreach (var (kind, change) in options)
        {
            var preview = await client.CompareForecastAsync(3, Goal, change, new(Project, Assistant));
            Assert.Empty(preview.Affected);
            Assert.Equal("/api/v1/me/insights/planning/scenario", server.Path);
            Assert.Equal(5, server.Body.EnumerateObject().Count());
            Assert.Equal(Project, server.Body.GetProperty("projectId").GetString());
            Assert.Equal(Assistant, server.Body.GetProperty("assistantId").GetString());
            Assert.Equal(3, server.Body.GetProperty("revision").GetInt32());
            Assert.Equal(Goal, server.Body.GetProperty("goalId").GetString());
            var scenario = server.Body.GetProperty("scenario");
            Assert.Equal(kind, scenario.GetProperty("type").GetString());
            foreach (var entry in scenario.EnumerateObject().Where(item => item.Name.EndsWith("At", StringComparison.Ordinal)))
                Assert.EndsWith("Z", entry.Value.GetString(), StringComparison.Ordinal);
        }

        await Assert.ThrowsAsync<ArgumentException>(() => client.CompareForecastAsync(3, Goal, new InsightScenario.Busy(date, date)));
        await Assert.ThrowsAsync<ArgumentException>(() => client.CompareForecastAsync(3, Goal, new InsightScenario.Prioritize(Goal)));
        await Assert.ThrowsAsync<ArgumentException>(() => client.CompareForecastAsync(3, Goal, new InsightScenario.Effort(0, 15)));
        Assert.Equal(6, server.Requests);
    }

    [Fact]
    public async Task ATimeConstraintDoesNotGrantPermissionToMergeWindowsOrAcceptStaleEvidence()
    {
        using var server = new Server();
        using var http = new HttpClient(server);
        var client = new InsightsClient(http, server, server, server);
        await client.GetNextActionAsync(3, availableMinutes: 15);
        Assert.Equal(15, server.Body.GetProperty("availableMinutes").GetInt32());
        Assert.False(server.Body.TryGetProperty("availableUntil", out _));
        await client.GetNextActionAsync(3, availableUntil: DateTimeOffset.UnixEpoch);
        Assert.False(server.Body.TryGetProperty("availableMinutes", out _));
        Assert.EndsWith("Z", server.Body.GetProperty("availableUntil").GetString(), StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetNextActionAsync(3, availableMinutes: 20, availableUntil: DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.GetNextActionAsync(3, availableMinutes: 1441));
        await Assert.ThrowsAsync<JsonException>(() => client.GetNextActionAsync(4));
        server.Estimate = 20;
        await Assert.ThrowsAsync<JsonException>(() => client.GetNextActionAsync(3, availableMinutes: 20));
        Assert.Equal(4, server.Requests);
    }

    [Fact]
    public async Task AGoalConstraintPreservesScopeAndRejectsARecommendationOutsideThatGoal()
    {
        using var server = new Server();
        using var http = new HttpClient(server);
        var client = new InsightsClient(http, server, server, server);
        await client.GetNextActionAsync(3, new(Project, Assistant), availableMinutes: 15);
        Assert.False(server.Body.TryGetProperty("goalId", out _));
        await client.GetNextActionAsync(3, new(Project, Assistant), goalId: Goal);
        Assert.Equal(Goal, server.Body.GetProperty("goalId").GetString());
        Assert.Equal(Project, server.Body.GetProperty("projectId").GetString());
        Assert.Equal(Assistant, server.Body.GetProperty("assistantId").GetString());
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetNextActionAsync(3, goalId: "invalid"));
        await Assert.ThrowsAsync<JsonException>(() => client.GetNextActionAsync(3, goalId: Project));
        Assert.Equal(3, server.Requests);
    }

    [Fact]
    public async Task AdviceHasOneSubjectAndOnlyExplicitDismissalCanWrite()
    {
        using var server = new Server();
        using var http = new HttpClient(server);
        var client = new ActivityClient(http, server, server, server);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAdviceAsync(3));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAdviceAsync(3, routineId: Goal, steps: ["Read notes"]));
        var result = await client.GetAdviceAsync(3, new(Project, Assistant), steps: ["Read notes"]);
        Assert.Equal("/api/v1/me/delegations/advice", server.Path);
        Assert.Equal("Read notes", server.Body.GetProperty("steps")[0].GetString());
        Assert.Equal(Project, server.Body.GetProperty("projectId").GetString());
        Assert.Equal(Assistant, server.Body.GetProperty("assistantId").GetString());
        Assert.Equal(1, server.Requests);
        Assert.False(server.Body.TryGetProperty("planId", out _));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAdviceAsync(3, planId: Goal, routineId: Goal));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAdviceAsync(3, steps: ["Read"], planId: "bad-id"));
        await client.GetAdviceAsync(3, steps: ["Read notes"], planId: Goal);
        Assert.Equal(Goal, server.Body.GetProperty("planId").GetString());
        Assert.Equal(2, server.Requests);
        await client.UpdateContinuityAsync(3, ActivityChange.DismissAdvice(result.Advice!.Id), new(Project, Assistant));
        Assert.Equal("/api/v1/me/activity/continuity", server.Path);
        Assert.Equal("dismissAdvice", server.Body.GetProperty("action").GetString());
        Assert.Equal(Goal, server.Body.GetProperty("adviceId").GetString());
        Assert.Equal(3, server.Body.GetProperty("revision").GetInt32());
    }

    [Fact]
    public async Task AdviceRejectsStaleResponsesAndInvalidEvidenceAfterAValidExample()
    {
        using var server = new Server();
        using var http = new HttpClient(server);
        var client = new ActivityClient(http, server, server, server);
        await Assert.ThrowsAsync<JsonException>(() => client.GetAdviceAsync(2, assignmentId: Goal));

        var first = new ActivityAdviceExample(Goal, "Example");
        foreach (var invalid in new[] { first with { Title = " " }, first with { AssignmentId = "invalid" } })
        {
            server.Advice = new(Goal, "Build", "Check", [first, invalid]);
            await Assert.ThrowsAsync<JsonException>(() => client.GetAdviceAsync(3, assignmentId: Goal));
        }

        server.Advice = null;
        Assert.Null((await client.GetAdviceAsync(3, assignmentId: Goal)).Advice);
    }

    [Fact]
    public void ProtocolDraftPreservesTheReviewedPlanId()
    {
        var request = GetDelegationAdviceBody.FromVariant3(new() { Revision = 3, Steps = ["Review"], PlanId = Goal });
        Assert.Equal(Goal, request.Value.GetProperty("planId").GetString());
        Assert.Equal(Goal, request.AsVariant3().PlanId);
        Assert.Throws<ArgumentException>(() => ActivityChange.DismissAdvice("invalid"));
    }

    [Fact]
    public async Task RejectsIncompleteEvidenceAndStepsThatExceedTheRequestedTime()
    {
        using var server = new Server { Incomplete = true };
        using var http = new HttpClient(server);
        var plans = new InsightsClient(http, server, server, server);
        var activity = new ActivityClient(http, server, server, server);
        await Assert.ThrowsAsync<JsonException>(() => plans.GetNextActionAsync(3, availableMinutes: 5));
        await Assert.ThrowsAsync<JsonException>(() => plans.CompareForecastAsync(3, Goal, new InsightScenario.Effort(1, 10)));
        await Assert.ThrowsAsync<JsonException>(() => activity.GetAdviceAsync(3, routineId: Goal));
        Assert.Equal(3, server.Requests);
    }

    [Fact]
    public async Task OwnerChangePreventsRetryingAReadWithAnotherAccountsCredentials()
    {
        using var server = new Server { Switch = true };
        using var http = new HttpClient(server);
        var client = new InsightsClient(http, server, server, server);
        await Assert.ThrowsAsync<OperationCanceledException>(() => client.GetNextActionAsync(3));
        Assert.Equal(1, server.Requests);
    }

    private sealed class Server : HttpMessageHandler, IGaiaEndpointProvider, IGaiaTokenProvider,
        IGaiaAuthRefreshHandler, IGaiaAuthorizationNotifications
    {
        public string ApiBaseUrl => "https://fixture.test/api/v1";

        public string GetAccessToken() => "fixture";

        public bool Switch { get; init; }

        public bool Incomplete { get; init; }

        public ActivityAdvice? Advice { get; set; } = new(Goal, "Build", "Check", [new(Goal, "Example")]);

        public int Estimate { get; set; } = 10;

        public string Path { get; private set; } = "";

        public JsonElement Body { get; private set; }

        public int Requests { get; private set; }

        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
        {
            AuthorizationGeneration++;
            AuthorizationChanged?.Invoke();
            return Task.FromResult<string?>("replacement");
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            if (Switch)
                return new(HttpStatusCode.Unauthorized);

            Path = request.RequestUri!.AbsolutePath;
            Body = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            object body = Path switch
            {
                "/api/v1/conversations" or "/api/v1/conversations/chat" => new { id = "chat", workUpdates = "on_request" },
                "/api/v1/me/insights/planning/next" => new InsightNextAction(3, DateTimeOffset.UnixEpoch, 10,
                    "recommended", new("Review", Estimate, "owner", "Blocks testing", Goal), []),
                "/api/v1/me/insights/planning/scenario" when Incomplete => new
                    { revision = 3, asOf = DateTimeOffset.UnixEpoch, assumption = "Move target", current = new { status = "on_track" }, affected = Array.Empty<string>(), limitations = Array.Empty<string>() },
                "/api/v1/me/delegations/advice" when Incomplete => new ActivityAdviceResult(3, new(Goal, "Build", "Check", [null!])),
                "/api/v1/me/insights/planning/scenario" => new InsightComparison(3, DateTimeOffset.UnixEpoch, "Move target", null, null, [], []),
                "/api/v1/me/delegations/advice" => new ActivityAdviceResult(3, Advice),
                "/api/v1/me/activity/continuity" => new ActivityContinuity(4, DateTimeOffset.UnixEpoch, [], 0, [], "inbox", true, [], [], [], []),
                _ => throw new InvalidOperationException(Path)
            };
            return new() { Content = JsonContent.Create(body) };
        }
    }
}
