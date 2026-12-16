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

    private sealed class Server : HttpMessageHandler, IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://test.invalid/api/v1";

        public string Path { get; private set; } = "";

        public int Count { get; private set; }

        public JsonElement Body { get; private set; }

        public string? GetAccessToken() => "owner";

        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            Assert.Equal("Bearer owner", request.Headers.Authorization?.ToString());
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
