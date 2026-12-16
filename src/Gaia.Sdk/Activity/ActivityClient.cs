using System.Globalization;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Activity;

/// <summary>Owner-scoped activity, delegated work and one-time device handoffs.</summary>
public sealed partial class ActivityClient(
    HttpClient httpClient,
    IGaiaEndpointProvider endpointProvider,
    IGaiaTokenProvider tokenProvider,
    IGaiaAuthRefreshHandler refreshHandler)
    : GaiaApiClient(httpClient, endpointProvider, tokenProvider, refreshHandler)
{
    private const string Delegations = "/me/delegations";
    private const string Handoffs = "/me/context/handoffs";

    public Task<DelegationCapabilities> CapabilitiesAsync(CancellationToken token = default) =>
        GetJsonAsync<DelegationCapabilities>($"{Delegations}/capabilities", token);

    public Task<DelegationAppointments> AppointmentsAsync(CancellationToken token = default) =>
        GetJsonAsync<DelegationAppointments>($"{Delegations}/appointments", token);

    public Task<DelegationCapabilities> SetPolicyAsync(DelegationPolicy policy, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentOutOfRangeException.ThrowIfNegative(policy.Revision);
        if (policy.OwnerDailyLimit is < 0 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(policy));

        return SendJsonAsync<DelegationCapabilities>(HttpMethod.Post, $"{Delegations}/policy", policy, token);
    }

    public Task<DelegationCapabilities> SetFrozenAsync(bool frozen, int revision, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        return SendJsonAsync<DelegationCapabilities>(HttpMethod.Post, $"{Delegations}/policy",
            new { frozen, revision }, token);
    }

    public Task<ActivitySummary> SummaryAsync(CancellationToken token = default) =>
        GetJsonAsync<ActivitySummary>("/me/activity/summary", token);

    public Task<ActivityFeed> ListAsync(ActivitySection section = ActivitySection.Now, string? cursor = null,
        int limit = 30, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 100);
        if (!Enum.IsDefined(section))
            throw new ArgumentOutOfRangeException(nameof(section));

        var path = "/me/activity?section=" + section.ToString().ToLowerInvariant() +
            "&limit=" + limit.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(cursor))
            path += "&cursor=" + Uri.EscapeDataString(cursor);

        return GetJsonAsync<ActivityFeed>(path, token);
    }

    public Task<Assignment> GetAsync(string assignmentId, CancellationToken token = default) =>
        GetJsonAsync<Assignment>(PathFor(assignmentId), token);

    public Task<Assignment> ProposeAsync(DelegationProposal proposal, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentException.ThrowIfNullOrWhiteSpace(proposal.Objective);
        if (proposal.ChangeLimit is < 0 or > 16)
            throw new ArgumentOutOfRangeException(nameof(proposal));
        var expiresAt = proposal.ExpiresAt?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        return SendJsonAsync<Assignment>(HttpMethod.Post, $"{Delegations}/proposals", new
        {
            proposal.Objective, proposal.Permission, proposal.Steps, expiresAt,
            proposal.ProjectId, proposal.AssistantId, proposal.GoalId, proposal.Replaces, proposal.ChangeLimit
        }, token);
    }

    /// <summary>Start only a reviewed proposal. Preserve the request ID across transport retries.</summary>
    public Task<Assignment> StartAsync(string proposalId, int revision, Guid requestId, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(proposalId);
        ArgumentOutOfRangeException.ThrowIfEqual(requestId, Guid.Empty);
        return SendJsonAsync<Assignment>(HttpMethod.Post, Delegations, new { proposalId, revision, requestId }, token);
    }

    /// <summary>Submit a command against the exact reviewed revision. A conflict requires fresh review.</summary>
    public Task<Assignment> CommandAsync(string assignmentId, string command, int revision, Guid requestId,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentOutOfRangeException.ThrowIfEqual(requestId, Guid.Empty);
        return SendJsonAsync<Assignment>(HttpMethod.Post, $"{PathFor(assignmentId)}/commands",
            new { command, revision, requestId }, token);
    }

    public Task<ActivityHandoff> ShareAsync(string assignmentId, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assignmentId);
        return SendJsonAsync<ActivityHandoff>(HttpMethod.Post, Handoffs, new { assignmentId }, token);
    }

    public Task<Assignment> ClaimAsync(string code, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return SendJsonAsync<Assignment>(HttpMethod.Post, $"{Handoffs}/claim", new { code }, token);
    }

    public async Task<bool> RevokeAsync(string code, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return (await SendJsonAsync<Revocation>(HttpMethod.Post, $"{Handoffs}/revoke", new { code }, token)).Revoked;
    }

    private static string PathFor(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id is "." or "..")
            throw new ArgumentException("Invalid assignment ID.", nameof(id));

        return $"{Delegations}/{Uri.EscapeDataString(id)}";
    }

    private sealed record Revocation(bool Revoked);
}
