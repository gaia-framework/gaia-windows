namespace Gaia.Sdk.Insights;

/// <summary>A short-lived offer attached to one active voice session. The prompt contains no insight details.</summary>
public sealed record InsightVoiceInvitation(string? Announcement, string? OfferId, int? Count);

public sealed partial class InsightsClient
{
    /// <summary>Reserve at most one offer. Call only on a supporting client able to request explicit consent.</summary>
    public Task<InsightVoiceInvitation> RequestBriefingOfferAsync(string conversationId, string sessionId,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        return SendJsonAsync<InsightVoiceInvitation>(HttpMethod.Post, $"{Root}/voice",
            new { conversationId, sessionId, briefing = true }, token);
    }

    /// <summary>Redeem a single-use invitation in the same conversation and session after an explicit decision.</summary>
    public async Task<string?> AnswerBriefingOfferAsync(string conversationId, string sessionId, string offerId,
        bool accept, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        if (!Guid.TryParseExact(offerId, "D", out var key) || key == Guid.Empty)
            throw new ArgumentException("Use the current voice offer ID.", nameof(offerId));

        var result = await SendJsonAsync<BriefingReceipt>(HttpMethod.Post, $"{Root}/voice",
            new { conversationId, sessionId, offerId, answer = accept ? "accept" : "decline" }, token);

        return accept && result is { Announcement: null, Briefing.Length: >= 1 and <= 1200 }
            ? result.Briefing : null;
    }

    private sealed record BriefingReceipt(string? Announcement, string? Briefing);
}
