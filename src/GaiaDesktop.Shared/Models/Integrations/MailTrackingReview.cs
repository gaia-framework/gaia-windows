using Gaia.Sdk.Contracts.Dto.Chat;
using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.Json;

namespace GaiaDesktop.Shared.Models.Integrations;

/// <summary>Both chat and voice authorize the same complete schedule, never a compact display preview.</summary>
internal sealed record MailTrackingReview(string Summary, params MailTrackingField[] Fields)
{
    private const string Invalid = "The mail schedule preview is incomplete or invalid. Reject this request and ask for a new review.";

    public string? Error => Fields.Length == 0 ? Invalid : null;

    public static bool Supports(string name) => name is "schedule_mail_briefing" or "track_mail_reply" or "cancel_mail_tracking";

    public static MailTrackingReview? Create(RunApprovalGatedToolCallDto call)
    {
        if (!Supports(call.ToolName))
            return null;

        var invalid = new MailTrackingReview("Check the mail schedule");
        if (call.RequestedPayloadPreview is not { ValueKind: JsonValueKind.Object } input
            || call.DisplayArguments?.Redactions is { Count: > 0 } || call.DisplayArguments?.Collapsed is { Count: > 0 })
            return invalid;

        if (call.ToolName == "cancel_mail_tracking")
            return Cancellation(input) ?? invalid;

        var provider = Text(input, "provider");
        if (provider is not ("google" or "microsoft")
            || Text(input, "providerAccountId") is not { } account
            || Text(input, "timeZone") is not { } timeZone
            || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone))
            return invalid;

        var service = provider == "google" ? "Gmail" : "Outlook";
        var mailbox = new MailTrackingField("providerAccountId", "Mailbox", $"{service} · {account}");
        var review = call.ToolName == "track_mail_reply"
            ? FollowUp(input, mailbox, zone) : Briefing(input, mailbox, timeZone);

        return review ?? invalid;
    }

    private static MailTrackingReview? Cancellation(JsonElement input)
    {
        var type = Text(input, "type");
        if (input.GetPropertyCount() != 2 || type is not ("briefing" or "followUp")
            || Text(input, "id") is not { Length: 36 } id || !Guid.TryParseExact(id, "D", out _))
            return null;

        return new("Stop mail tracking",
            new("type", "Stop checking", type == "briefing" ? "Inbox briefing" : "Reply follow-up"),
            new("id", "Schedule ID", id));
    }

    private static MailTrackingReview? Briefing(JsonElement input, MailTrackingField mailbox, string zone)
    {
        if (input.GetPropertyCount() != 6 || Text(input, "localTime") is not { } time
            || !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || !input.TryGetProperty("lookbackHours", out var hours) || hours.ValueKind != JsonValueKind.Number
            || !hours.TryGetInt32(out var count) || count is not (12 or 24)
            || !input.TryGetProperty("weekdaysOnly", out var weekdays) || weekdays.ValueKind is not (JsonValueKind.False or JsonValueKind.True))
            return null;

        return new("Schedule an inbox briefing", mailbox,
            new("localTime", "Check at", $"{time} · {zone}"),
            new("weekdaysOnly", "Repeat", weekdays.GetBoolean() ? "Weekdays" : "Every day"),
            new("lookbackHours", "Count unread messages", $"Last {count} hours"));
    }

    private static MailTrackingReview? FollowUp(JsonElement input, MailTrackingField mailbox, TimeZoneInfo zone)
    {
        if (input.GetPropertyCount() != 7 || MessageId(input) is not { } message
            || Text(input, "version", 1024) is not { } version
            || Text(input, "expectedEmail", 254) is not { } email
            || !MailAddress.TryCreate(email, out var address) || address.Address != email)
            return null;

        if (Text(input, "dueAt") is not { } due
            || !DateTimeOffset.TryParseExact(due, ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm'Z'"],
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var deadline))
            return null;

        return new("Track a reply", mailbox,
            new("expectedEmail", "Waiting for", email),
            new("timeZone", "Deadline", $"{TimeZoneInfo.ConvertTime(deadline, zone):g} · {zone.Id}"),
            new("dueAt", "Exact time (UTC)", due),
            new("messageId", "Sent message ID", message),
            new("version", "Message version", version));
    }

    private static string? MessageId(JsonElement input)
    {
        var id = Text(input, "messageId", 512);

        return id is not (null or "." or "..") && id.All(c => char.IsAsciiLetterOrDigit(c) || "_=+@.~!-".Contains(c))
            ? id : null;
    }

    private static string? Text(JsonElement input, string key, int limit = 200)
    {
        if (!input.TryGetProperty(key, out var field) || field.ValueKind != JsonValueKind.String)
            return null;

        var text = field.GetString();

        return !string.IsNullOrWhiteSpace(text) && text.Length <= limit
            && !text.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format)
            ? text : null;
    }
}

internal sealed record MailTrackingField(string Key, string Label, string Value);
