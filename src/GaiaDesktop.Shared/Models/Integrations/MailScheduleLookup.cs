using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;
using System.Globalization;
using System.Net.Mail;

namespace GaiaDesktop.Shared.Models.Integrations;

/// <summary>Bind the lookup when a chat or voice task starts. Live voice can span multiple sign-ins.</summary>
public sealed class MailScheduleLookup(InsightsClient client, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens)
{
    internal MailScheduleSession Bind()
    {
        var server = endpoint.ApiBaseUrl;
        var authority = tokens as IGaiaAuthorizationNotifications;
        var generation = authority?.AuthorizationGeneration;

        return new(client, () => generation.HasValue && generation == authority?.AuthorizationGeneration
            && server == endpoint.ApiBaseUrl);
    }
}

internal sealed record MailScheduleTarget(string Type, string Id);

internal sealed class VerifiedMailSchedules(
    Func<bool> current, Dictionary<MailScheduleTarget, MailTrackingField[]> entries)
{
    internal bool Current => current();

    internal MailTrackingField[]? Details(MailScheduleTarget target) => Current ? entries.GetValueOrDefault(target) : null;
}

internal sealed class MailScheduleSession(InsightsClient client, Func<bool> current)
{
    internal async Task<VerifiedMailSchedules?> VerifyAsync(PendingRunApprovalDto? approval, CancellationToken token)
    {
        if (approval?.GatedToolCalls is not { Count: > 0 } calls || !current())
            return null;

        var targets = calls.Where(call => call?.ToolName == "cancel_mail_tracking")
            .Select(call => MailTrackingReview.Create(call)?.Target).OfType<MailScheduleTarget>().Distinct().ToArray();
        if (targets.Length == 0)
            return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var matches = new Dictionary<MailScheduleTarget, MailTrackingField[]>();
        try
        {
            IReadOnlyList<MailBriefing>? briefings = null;
            IReadOnlyList<MailFollowUp>? followUps = null;
            foreach (var target in targets)
            {
                if (!current() || timeout.IsCancellationRequested)
                    return null;

                if (target.Type == "briefing")
                {
                    briefings ??= await client.GetMailBriefingsAsync(timeout.Token);
                    matches[target] = Describe(briefings.Single(row => row.Id == target.Id));
                }
                else
                {
                    followUps ??= await client.GetMailFollowUpsAsync(timeout.Token);
                    matches[target] = Describe(followUps.Single(row => row.Id == target.Id));
                }
            }

            return current() && !timeout.IsCancellationRequested ? new(current, matches) : null;
        }
        catch (Exception)
        {
            // An unavailable, missing or ambiguous schedule leaves the whole approval reject-only.
            return null;
        }
    }

    private static MailTrackingField Mailbox(string provider, string account, string timeZone)
    {
        if (provider is not ("google" or "microsoft") || MailTrackingReview.SafeText(account) == null
            || MailTrackingReview.SafeText(timeZone, 80) == null || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _))
            throw new InvalidDataException();

        var service = provider == "google" ? "Gmail" : "Outlook";
        return new("providerAccountId", "Mailbox", $"{service} · {account}");
    }

    private static MailTrackingField[] Describe(MailBriefing item)
    {
        if (!TimeOnly.TryParseExact(item.LocalTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || item.LookbackHours is not (12 or 24))
            throw new InvalidDataException();

        return [
            Mailbox(item.Provider, item.ProviderAccountId, item.TimeZone),
            new("localTime", "Check at", $"{item.LocalTime} · {item.TimeZone}"),
            new("weekdaysOnly", "Repeat", item.WeekdaysOnly ? "Weekdays" : "Every day"),
            new("lookbackHours", "Count unread messages", $"Last {item.LookbackHours} hours")
        ];
    }

    private static MailTrackingField[] Describe(MailFollowUp item)
    {
        if (item.DueAt == default || MailTrackingReview.SafeText(item.MessageId, 512) == null
            || MailTrackingReview.SafeText(item.ExpectedEmail, 254) == null
            || !MailAddress.TryCreate(item.ExpectedEmail, out var address) || address.Address != item.ExpectedEmail)
            throw new InvalidDataException();

        var mailbox = Mailbox(item.Provider, item.ProviderAccountId, item.TimeZone);
        var due = TimeZoneInfo.ConvertTime(item.DueAt, TimeZoneInfo.FindSystemTimeZoneById(item.TimeZone));
        return [
            mailbox,
            new("expectedEmail", "Waiting for", item.ExpectedEmail),
            new("dueAt", "Deadline", $"{due:g} · {item.TimeZone}"),
            new("messageId", "Sent message ID", item.MessageId)
        ];
    }
}
