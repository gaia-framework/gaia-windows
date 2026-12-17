using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Activity;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Tests.Activity;

public sealed class ActivityClientTests
{
    [Fact]
    public async Task AssignmentLimitsAndDeliveryMetricsUseTheOwnerContract()
    {
        using var backend = new Server();
        using var http = new HttpClient(backend);
        var client = new ActivityClient(http, backend, backend, backend);
        var proposal = new DelegationProposal("Track", "track", ["Manual"]);
        await client.ProposeAsync(proposal);
        Assert.False(backend.Body.TryGetProperty("changeLimit", out _));
        await client.ProposeAsync(proposal with { ChangeLimit = 0 });
        Assert.Equal(0, backend.Body.GetProperty("changeLimit").GetInt32());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.ProposeAsync(proposal with { ChangeLimit = 17 }));
        var policy = await client.CapabilitiesAsync();
        Assert.Equal(3, policy.Metrics?.DuplicateChangesBlocked);
        Assert.Equal(5, policy.Metrics?.PendingNotifications);
    }

    [Fact]
    public async Task AppointmentReadAndOwnerSettingsDistinguishResetFromAnUnspecifiedLimit()
    {
        using var backend = new Server();
        using var http = new HttpClient(backend);
        var client = new ActivityClient(http, backend, backend, backend);
        var calendar = await client.AppointmentsAsync();
        Assert.Empty(calendar.Items);
        Assert.True(calendar.Incomplete);
        Assert.Equal("GET /api/v1/me/delegations/appointments", backend.Path);

        var capabilities = await client.SetPolicyAsync(new(1, false, 0, false));
        Assert.Equal("POST /api/v1/me/delegations/policy", backend.Path);
        Assert.Equal(0, backend.Body.GetProperty("ownerDailyLimit").GetInt32());
        Assert.False(backend.Body.GetProperty("contextAllowed").GetBoolean());
        Assert.Equal(20, capabilities.DailyChangeLimit);
        Assert.Equal(2, capabilities.DailyChangesUsed);
        await client.SetPolicyAsync(new(2, false, null));
        Assert.Equal(JsonValueKind.Null, backend.Body.GetProperty("ownerDailyLimit").ValueKind);
        Assert.False(backend.Body.TryGetProperty("contextAllowed", out _));
        await client.SetFrozenAsync(true, 3);
        Assert.False(backend.Body.TryGetProperty("ownerDailyLimit", out _));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.SetPolicyAsync(new(0, false, -1)));
    }

    [Theory]
    [InlineData("https://user:pass@github.com/owner/repo/pull/42")]
    [InlineData("https://github.com.example.com/owner/repo/pull/42")]
    [InlineData("http://github.com/owner/repo/pull/42")]
    [InlineData("https://github.com/owner/repo/../repo/pull/42")]
    [InlineData("https://github.com/owner/repo/pull/1%2F2")]
    [InlineData("https://github.com/owner/repo/issues/42")]
    public void SelectionRejectsAmbiguousAndUntrustedSources(string value) =>
        Assert.Null(ActivityClient.CanonicalGitHubLink(value));

    [Fact]
    public async Task ExplicitSelectionHasOnlyCanonicalReferenceAndExactScope()
    {
        using var backend = new Server();
        using var http = new HttpClient(backend);
        var client = new ActivityClient(http, backend, backend, backend);
        var signal = new ActivitySignal(Guid.NewGuid(), 42, DateTimeOffset.UnixEpoch, "project");
        const string url = "https://github.com/owner/repo/pull/42";

        var preview = await client.SelectLinkAsync(signal, url + "/?secret=opaque#fragment");
        Assert.Equal("POST /api/v1/me/context/selections", backend.Path);
        Assert.Equal(url, backend.Body.GetProperty("url").GetString());
        Assert.Equal("project", backend.Body.GetProperty("projectId").GetString());
        Assert.Equal("plan", backend.Body.GetProperty("purpose").GetString());
        Assert.Equal(42, backend.Body.GetProperty("sequence").GetInt32());
        Assert.False(backend.Body.TryGetProperty("assignmentId", out _));

        var resolved = await client.ResolveAsync(signal, preview.SelectionId);
        Assert.Single(resolved.Steps);
        Assert.Equal(3, backend.Body.EnumerateObject().Count());
        Assert.Equal(signal.DeviceSessionId, backend.Body.GetProperty("deviceSessionId").GetGuid());
        Assert.Equal(preview.SelectionId, backend.Body.GetProperty("selectionId").GetGuid());
        Assert.Equal("project", backend.Body.GetProperty("projectId").GetString());

        var plan = await client.SelectPlanAsync(signal with { Sequence = 43 }, new("assignment", 8));
        Assert.False(backend.Body.TryGetProperty("url", out _));
        Assert.Equal("assignment", backend.Body.GetProperty("assignmentId").GetString());
        Assert.Equal(8, backend.Body.GetProperty("revision").GetInt32());
        Assert.True(await client.ClearAsync(signal.DeviceSessionId, plan.SelectionId));
        Assert.Equal(2, backend.Body.EnumerateObject().Count());
        Assert.Equal(plan.SelectionId, backend.Body.GetProperty("selectionId").GetGuid());
    }

    [Fact]
    public async Task OwnerOperationsBindScopeRevisionAndOpaqueRequestIds()
    {
        using var backend = new Server();
        using var http = new HttpClient(backend);
        var client = new ActivityClient(http, backend, backend, backend);

        var capabilities = await client.CapabilitiesAsync();
        Assert.Equal("execute", capabilities.Mode);
        Assert.Equal(1, (await client.SummaryAsync()).NeedsYou);

        var feed = await client.ListAsync(ActivitySection.History, "opaque+/?&", 10);
        Assert.Equal("GET /api/v1/me/activity?section=history&limit=10&cursor=opaque%2B%2F%3F%26", backend.Path);
        Assert.Equal("future-source", Assert.Single(feed.Items).Source);

        var at = new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.FromHours(-5));
        var proposal = await client.ProposeAsync(new("Release", "track", ["Manual"], at, "project", GoalId: "goal"));
        Assert.Equal("POST /api/v1/me/delegations/proposals", backend.Path);
        Assert.Equal("project", backend.Body.GetProperty("projectId").GetString());
        Assert.Equal("goal", backend.Body.GetProperty("goalId").GetString());
        Assert.Equal(at.UtcDateTime, backend.Body.GetProperty("expiresAt").GetDateTime());
        Assert.False(backend.Body.TryGetProperty("assistantId", out _));

        var requestId = Guid.NewGuid();
        await client.StartAsync(proposal.Id, proposal.Revision, requestId);
        Assert.Equal("POST /api/v1/me/delegations", backend.Path);
        Assert.Equal(3, backend.Body.EnumerateObject().Count());
        Assert.Equal(requestId, backend.Body.GetProperty("requestId").GetGuid());
        Assert.Equal(proposal.Id, backend.Body.GetProperty("proposalId").GetString());
        Assert.Equal(2, backend.Body.GetProperty("revision").GetInt32());

        var assignment = await client.GetAsync("assignment");
        Assert.Equal("GET /api/v1/me/delegations/assignment", backend.Path);
        var decision = Guid.NewGuid();
        await client.CommandAsync(assignment.SourceId, "confirm", assignment.Revision, decision);
        Assert.Equal("POST /api/v1/me/delegations/assignment/commands", backend.Path);
        Assert.Equal(3, backend.Body.EnumerateObject().Count());
        Assert.Equal(decision, backend.Body.GetProperty("requestId").GetGuid());
        Assert.Equal("confirm", backend.Body.GetProperty("command").GetString());
        Assert.Equal(2, backend.Body.GetProperty("revision").GetInt32());
    }

    [Fact]
    public async Task HandoffStaysInTheBodyAndInvalidRequestsNeverLeaveTheClient()
    {
        using var backend = new Server();
        using var http = new HttpClient(backend);
        var client = new ActivityClient(http, backend, backend, backend);

        var invite = await client.ShareAsync("assignment");
        Assert.Equal("assignment", backend.Body.GetProperty("assignmentId").GetString());
        await client.ClaimAsync(invite.Code);
        Assert.Equal("POST /api/v1/me/context/handoffs/claim", backend.Path);
        Assert.Equal(invite.Code, backend.Body.GetProperty("code").GetString());
        Assert.True(await client.RevokeAsync(invite.Code));
        Assert.Equal("POST /api/v1/me/context/handoffs/revoke", backend.Path);
        Assert.Equal(invite.Code, backend.Body.GetProperty("code").GetString());

        await Assert.ThrowsAsync<ArgumentException>(() => client.GetAsync(".."));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.CommandAsync("assignment", "pause", 7, Guid.Empty));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.ListAsync(limit: 0));
        Assert.Equal(3, backend.Count);
    }

    [Fact]
    public async Task ContinuityBindsTheReviewedScopeAndSendsExactlyOneAction()
    {
        using var backend = new Server();
        using var http = new HttpClient(backend);
        var client = new ActivityClient(http, backend, backend, backend);
        var personal = await client.GetContinuityAsync();
        Assert.Equal("GET /api/v1/me/activity/continuity", backend.Path);
        Assert.Equal("Waiting", Assert.Single(personal.Items).Reason);
        var routine = Assert.Single(personal.Routines);
        var previous = Assert.Single(routine.History!);
        Assert.False(previous.Enabled);
        Assert.Equal("owner/app", Assert.Single(previous.Parameters!).Value);
        Assert.Equal("a", Assert.Single(routine.Executions!).AssignmentId);
        await client.UpdateContinuityAsync(personal.Revision, ActivityChange.MarkReviewed(personal));
        Assert.Equal("POST /api/v1/me/activity/continuity", backend.Path);
        Assert.Equal(3, backend.Body.EnumerateObject().Count());
        Assert.Equal("2027-01-01T00:00:00.123Z", backend.Body.GetProperty("asOf").GetString());
        Assert.Equal("seen", backend.Body.GetProperty("action").GetString());

        var scope = new ActivityScope(Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var id = Guid.NewGuid().ToString();
        await client.GetContinuityAsync(scope);
        Assert.Equal($"GET /api/v1/me/activity/continuity?projectId={scope.ProjectId}&assistantId={scope.AssistantId}", backend.Path);
        var changes = new (ActivityChange Change, string Action, string Fields)[]
        {
            (ActivityChange.Settings("important", false), "settings", "alerts learning"),
            (ActivityChange.CreateObjective("Launch", ["Check", "Prepare"]), "objective", "title milestones"),
            (ActivityChange.CreateObjective("Launch", ["Check"], personal.AsOf), "objective", "title milestones targetAt"),
            (ActivityChange.UpdateObjective(id, "advance"), "advance", "goalId"),
            (ActivityChange.SaveRoutine(new(id, 8), "Review"), "routine", "title assignmentId assignmentRevision"),
            (ActivityChange.ForgetLesson(id), "forget", "lessonId"),
            (ActivityChange.DeleteRoutine(id), "deleteRoutine", "routineId"),
            (ActivityChange.PlanNextSteps("Launch"), "plan", "objective"),
            (ActivityChange.PlanNextSteps("Launch", ["Check"]), "plan", "objective milestones"),
            (ActivityChange.PlanObjective(id), "plan", "goalId"),
            (ActivityChange.CreateLinkedObjective("Release", ["Read checks"], id), "objective", "insightGoalId title milestones"),
            (ActivityChange.Planning(true, true, false, 2), "planning", "suggestPlans autoReplan suggestRoutines maxReplans"),
            (ActivityChange.UseRoutine(id, new Dictionary<string, string> { ["p1"] = "owner/repo" }), "plan", "routineId inputs"),
            (ActivityChange.EditRoutine(id, 2, "Release", new Dictionary<string, string>(), false), "editRoutine", "routineId version title defaults enabled"),
            (ActivityChange.RestoreRoutine(id, 2, 1), "restoreRoutine", "routineId version restoreVersion"),
            (ActivityChange.UseRoutine(id), "plan", "routineId"),
            (ActivityChange.Replan(new(id, 8)), "plan", "assignmentId assignmentRevision"),
            (ActivityChange.ProposePlan(id, "Review", ["Check"]), "propose", "planId title steps"),
            (ActivityChange.DiscardPlan(id), "discard", "planId")
        };

        foreach (var (change, action, fields) in changes)
        {
            await client.UpdateContinuityAsync(42, change, scope);
            Assert.Equal("POST /api/v1/me/activity/continuity", backend.Path);
            Assert.Equal(action, backend.Body.GetProperty("action").GetString());
            Assert.Equal(42, backend.Body.GetProperty("revision").GetInt32());
            Assert.Equal(scope.ProjectId, backend.Body.GetProperty("projectId").GetString());
            Assert.Equal(scope.AssistantId, backend.Body.GetProperty("assistantId").GetString());
            Assert.Equal(("action revision projectId assistantId " + fields).Split(' ').Order(),
                backend.Body.EnumerateObject().Select(pair => pair.Name).Order());
            if (backend.Body.TryGetProperty("assignmentRevision", out var version))
                Assert.Equal(8, version.GetInt32());
        }
    }

    [Fact]
    public async Task LargeRoutineParameterKeysSurvivePreviewAndEditing()
    {
        using var backend = new Server();
        using var http = new HttpClient(backend);
        var client = new ActivityClient(http, backend, backend, backend);
        var id = Guid.NewGuid().ToString();
        var values = new Dictionary<string, string> { ["p100"] = "owner/repo", ["p999"] = "v2" };

        await client.UpdateContinuityAsync(42, ActivityChange.UseRoutine(id, values));
        Assert.Equal("owner/repo", backend.Body.GetProperty("inputs").GetProperty("p100").GetString());
        await client.UpdateContinuityAsync(43, ActivityChange.EditRoutine(id, 3, "Release", values, true));
        Assert.Equal("v2", backend.Body.GetProperty("defaults").GetProperty("p999").GetString());

        Assert.Throws<ArgumentException>(() => ActivityChange.UseRoutine(id, new Dictionary<string, string> { ["p1000"] = "v2" }));
        Assert.Throws<ArgumentException>(() => ActivityChange.UseRoutine(id, new Dictionary<string, string> { ["p010"] = "v2" }));
    }

    [Fact]
    public void InvalidBriefingChangesCannotBecomeAssignments()
    {
        var id = Guid.NewGuid().ToString();
        Assert.Throws<ArgumentException>(() => ActivityChange.Settings("everything", true));
        Assert.Throws<ArgumentException>(() => ActivityChange.UseRoutine(id, new Dictionary<string, string> { ["p1"] = "a\nb" }));
        Assert.Throws<ArgumentException>(() => ActivityChange.UseRoutine(id, new Dictionary<string, string> { ["id"] = id }));
        Assert.Throws<ArgumentOutOfRangeException>(() => ActivityChange.RestoreRoutine(id, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ActivityChange.Planning(true, true, true, 11));
        Assert.Throws<ArgumentException>(() => ActivityChange.CreateObjective("Launch", []));
        Assert.Throws<ArgumentException>(() => ActivityChange.UpdateObjective(id, "start"));
        Assert.Throws<ArgumentException>(() => ActivityChange.ProposePlan(id, "Launch", ["one\ntwo"]));
        Assert.Throws<ArgumentException>(() => ActivityChange.ProposePlan(id, "Launch", [new string('x', 301)]));
        Assert.Throws<ArgumentException>(() => ActivityChange.PlanNextSteps("Launch", Enumerable.Repeat("a", 17).ToArray()));
        Assert.Throws<ArgumentOutOfRangeException>(() => ActivityChange.Replan(new(id, 0)));
        Assert.Throws<ArgumentException>(() => ActivityChange.DiscardPlan(".."));
        Assert.Throws<ArgumentException>(() => ActivityChange.MarkReviewed(new(0, DateTimeOffset.UnixEpoch,
            ["insight"], 0, [], "inbox", false, [], [], [], [])));
    }

    [Theory]
    [InlineData("same", 2)]
    [InlineData("account", 1)]
    [InlineData("endpoint", 1)]
    public async Task AReviewedChangeCanOnlyRenewCredentialsWithinTheSameOwnerAndEndpoint(string renewal, int requests)
    {
        using var backend = new Server { Renewal = renewal };
        using var http = new HttpClient(backend);
        var client = new ActivityClient(http, backend, backend, backend);
        var save = client.UpdateContinuityAsync(42, ActivityChange.Settings("important", false));
        if (renewal == "same")
            Assert.Equal(42, (await save).Revision);
        else
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save);

        Assert.Equal(requests, backend.Count);
    }

    private sealed class Server : HttpMessageHandler, IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler,
        IGaiaAuthorizationNotifications
    {
        public string ApiBaseUrl { get; private set; } = "https://test.invalid/api/v1";

        public string? Renewal { get; init; }

        public long AuthorizationGeneration { get; private set; }

        public event Action? AuthorizationChanged;

        public string Path { get; private set; } = "";

        public int Count { get; private set; }

        public JsonElement Body { get; private set; }

        public string? GetAccessToken() => "owner";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
        {
            if (Renewal == "account")
            {
                AuthorizationGeneration++;
                AuthorizationChanged?.Invoke();
            }
            if (Renewal == "endpoint")
                ApiBaseUrl = "https://another.invalid/api/v1";

            return Task.FromResult<string?>(Renewal == null ? null : "renewed");
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            if (Count == 1 && Renewal != null)
                return new(HttpStatusCode.Unauthorized);

            Assert.Equal(Renewal == null ? "Bearer owner" : "Bearer renewed", request.Headers.Authorization?.ToString());
            Path = $"{request.Method} {request.RequestUri!.PathAndQuery}";
            if (request.Content != null)
                Body = await request.Content.ReadFromJsonAsync<JsonElement>(token);

            object body = request.RequestUri.Segments[^1] switch
            {
                "capabilities" => new
                {
                    enabled = true, mode = "execute", context = true, maxSteps = 16,
                    metrics = new DelegationMetrics(5, 2, 1, 3, 4, 5, 1)
                },
                "appointments" => new { items = Array.Empty<object>(), incomplete = true },
                "policy" => new { enabled = true, mode = "execute", context = false, maxSteps = 16, dailyChangeLimit = 20, dailyChangesUsed = 2 },
                "summary" => new { needsYou = 1, active = 2, asOf = DateTimeOffset.UnixEpoch },
                "continuity" => new ActivityContinuity(42, new DateTimeOffset(2026, 12, 31, 19, 0, 0, 123, TimeSpan.FromHours(-5)),
                    [], 1, [new() { Id = "1", Source = "delegation", SourceId = "a", Title = "Review", Status = "review", Reason = "Waiting" }],
                    "inbox", false, [], [new ActivityRoutine("r", "Release", ["Check release"], 1)
                    {
                        History = [new ActivityRoutineVersion(1, "Release")
                        {
                            Enabled = false,
                            Parameters = [new("p1", "Repository", "repository", "owner/app")]
                        }],
                        Executions = [new("a", 2, "Check release", "completed", DateTimeOffset.UnixEpoch)]
                    }], [], []),
                "activity" => new { items = new[] { new { id = "id", sourceId = "id", source = "future-source", title = "Title", status = "pending" } } },
                "handoffs" => new { code = "ABCDEF", expiresAt = DateTimeOffset.UnixEpoch },
                "revoke" => new { revoked = true },
                "selections" => new { selectionId = Guid.NewGuid(), expiresAt = DateTimeOffset.UnixEpoch, title = "Review" },
                "resolve" => new { steps = new[] { "Manual" } },
                "clear" => new { cleared = true },
                _ => new
                {
                    id = "assignment", source = "delegation", sourceId = "assignment", status = "proposed",
                    title = "Release", objective = "Release", revision = 2, permission = "track", expiresAt = DateTimeOffset.UnixEpoch
                }
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
        }
    }
}
