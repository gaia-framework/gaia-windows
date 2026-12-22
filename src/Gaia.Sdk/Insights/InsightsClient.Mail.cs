using System.Text.Json.Serialization;

namespace Gaia.Sdk.Insights;

public sealed record MailFollowUp(string Id, string Provider, string ProviderAccountId, string MessageId,
    string ExpectedEmail, DateTimeOffset DueAt, string TimeZone, string Status, DateTimeOffset? CheckedAt = null);

public sealed record MailFollowUpRequest(string Provider, string ProviderAccountId, string MessageId, string Version,
    string ExpectedEmail, DateTimeOffset DueAt, string TimeZone);

public sealed record MailBriefingRequest(string Provider, string ProviderAccountId, string TimeZone,
    string LocalTime, int LookbackHours, bool WeekdaysOnly);

public sealed record MailBriefing(string Id, string Provider, string ProviderAccountId, string TimeZone,
    string LocalTime, int LookbackHours, [property: JsonRequired] bool WeekdaysOnly, string Status, DateTimeOffset? CheckedAt = null,
    int? Unread = null, bool? Partial = null);

public sealed partial class InsightsClient
{
    private const string BriefingPath = Root + "/mail-briefings";

    public async Task<IReadOnlyList<MailBriefing>> GetMailBriefingsAsync(CancellationToken token = default)
        => (await SendScopedAsync<Briefings>(HttpMethod.Get, BriefingPath, null, token)).Items;

    public Task<MailBriefing> ScheduleMailBriefingAsync(MailBriefingRequest request, CancellationToken token = default)
        => SendScopedAsync<MailBriefing>(HttpMethod.Post, BriefingPath, request, token);

    public async Task<bool> CancelMailBriefingAsync(string id, CancellationToken token = default)
    {
        if (!Guid.TryParseExact(id, "D", out var parsed))
            throw new ArgumentException("Invalid briefing ID.", nameof(id));

        return (await SendScopedAsync<FollowReceipt>(HttpMethod.Delete, $"{BriefingPath}/items/{parsed:D}", null, token)).Cancelled;
    }

    private sealed record Briefings(MailBriefing[] Items);

    private const string MailPath = Root + "/mail-follow-ups";

    public async Task<IReadOnlyList<MailFollowUp>> GetMailFollowUpsAsync(CancellationToken token = default)
        => (await SendScopedAsync<FollowUps>(HttpMethod.Get, MailPath, null, token)).Items;

    public Task<MailFollowUp> FollowMailAsync(MailFollowUpRequest request, CancellationToken token = default)
        => SendScopedAsync<MailFollowUp>(HttpMethod.Post, MailPath, new
        {
            request.Provider, request.ProviderAccountId, request.MessageId, request.Version,
            request.ExpectedEmail, dueAt = Instant(request.DueAt), request.TimeZone
        }, token);

    public async Task<bool> CancelMailFollowUpAsync(string id, CancellationToken token = default)
    {
        if (!Guid.TryParseExact(id, "D", out var parsed))
            throw new ArgumentException("Invalid follow-up ID.", nameof(id));

        return (await SendScopedAsync<FollowReceipt>(HttpMethod.Delete, $"{MailPath}/items/{parsed:D}", null, token)).Cancelled;
    }

    private sealed record FollowReceipt(bool Cancelled);

    private sealed record FollowUps(MailFollowUp[] Items);
}
