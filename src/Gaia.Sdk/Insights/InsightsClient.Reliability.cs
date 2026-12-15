namespace Gaia.Sdk.Insights;

public sealed partial class InsightsClient
{
    /// <summary>Respond to the displayed revision. Opening an insight does not acknowledge delivery.</summary>
    public Task<Insight> RespondAsync(string id, int revision, string action, CancellationToken token = default)
    {
        if (action is not ("acknowledge" or "protect" or "unprotect" or "useful" or "bad_timing" or
            "prefer_push" or "prefer_voice" or "accurate" or "incorrect" or "already_done" or "missed" or "clear_outcome"))
            throw new ArgumentException("Unknown insight response.", nameof(action));

        return SendJsonAsync<Insight>(HttpMethod.Post, $"{ItemPath(id)}/response", new { revision, action }, token);
    }

    /// <summary>Report receipt of a verified alert on a device, separately from user acknowledgement.</summary>
    public Task<Insight> ConfirmReceiptAsync(string id, int revision, Guid notificationId, CancellationToken token = default)
    {
        if (notificationId == Guid.Empty)
            throw new ArgumentException("Provide the notification identifier.", nameof(notificationId));

        return SendJsonAsync<Insight>(HttpMethod.Post, $"{ItemPath(id)}/response",
            new { revision, action = "received", notificationId }, token);
    }

    /// <summary>Review a ranking or timing suggestion for one destination. Channel advice can only be dismissed here.</summary>
    public Task<InsightContinuity> ReviewSuggestionAsync(int revision, string id, bool accept,
        InsightScope? scope = null, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return SendJsonAsync<InsightContinuity>(HttpMethod.Post, ContinuityPath, new
        {
            revision, scope?.ProjectId, scope?.AssistantId,
            action = accept ? "accept_suggestion" : "dismiss_suggestion", id
        }, token);
    }
}
