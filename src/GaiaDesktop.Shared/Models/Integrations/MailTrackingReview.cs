using Gaia.Sdk.Contracts.Dto.Chat;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace GaiaDesktop.Shared.Models.Integrations;

/// <summary>Both chat and voice authorize the same complete schedule, never a compact display preview.</summary>
internal sealed record MailTrackingReview(string Summary, params MailTrackingField[] Fields)
{
    private const string Invalid = "The mail schedule preview is incomplete or invalid. Reject this request and ask for a new review.";

    public MailScheduleTarget? Target { get; private init; }

    public string? Error
    {
        get
        {
            if (Fields.Length > 0)
                return null;

            if (Target == null)
                return Invalid;

            return "The schedule has not been verified. If details remain unavailable, reject this request and check Desk.";
        }
    }

    public static bool Supports(string name) => name is "schedule_mail_briefing" or "track_mail_reply" or "cancel_mail_tracking";

    public static MailTrackingReview? Create(RunApprovalGatedToolCallDto call, VerifiedMailSchedules? schedules = null)
    {
        if (!Supports(call.ToolName))
            return null;

        var invalid = new MailTrackingReview("Check the mail schedule");
        if (call.ApprovalCategory is not (null or "automation")
            || call.RequestedPayloadPreview is not { ValueKind: JsonValueKind.Object } input
            || !MatchesDisplay(call.DisplayArguments, input))
            return invalid;

        if (call.ToolName == "cancel_mail_tracking")
            return Cancellation(input, schedules) ?? invalid;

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

    internal static bool MatchesDisplay(ToolArgumentDisplayDto? display, JsonElement frozen)
        => display == null || display.Redactions is { Count: 0 } && display.Collapsed is { Count: 0 }
            && display.Value.ValueKind == JsonValueKind.Object && JsonElement.DeepEquals(display.Value, frozen);

    private static MailTrackingReview? Cancellation(JsonElement input, VerifiedMailSchedules? schedules)
    {
        var type = Text(input, "type");
        if (input.GetPropertyCount() != 2 || type is not ("briefing" or "followUp")
            || Text(input, "id") is not { Length: 36 } id || !Guid.TryParseExact(id, "D", out _))
            return null;

        var target = new MailScheduleTarget(type, id);
        if (schedules?.Details(target) is not { } details)
            return new("Check the mail schedule") { Target = target };

        return new("Stop mail tracking", [
            new("type", "Stop checking", type == "briefing" ? "Inbox briefing" : "Reply follow-up"),
            .. details,
            new("id", "Schedule ID", id)
        ]);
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
            || !DeskEmailAddress.IsValid(email))
            return null;

        if (Text(input, "dueAt") is not { } due || !TryPreviewDeadline(due, out var deadline))
            return null;

        return new("Track a reply", mailbox,
            new("expectedEmail", "Waiting for", email),
            new("timeZone", "Deadline", $"{TimeZoneInfo.ConvertTime(deadline, zone):g} · {zone.Id}"),
            new("dueAt", "Exact time (UTC)", due),
            new("messageId", "Sent message ID", message),
            new("version", "Message version", version));
    }

    private static bool TryPreviewDeadline(string due, out DateTimeOffset deadline)
    {
        // The API accepts fractional seconds beyond .NET tick precision. Validate
        // every digit, then use whole seconds only for the local minute preview.
        // The original UTC text stays in the approval and its exact-time row.
        if (due.Length > 20 && due[19] == '.' && due.EndsWith('Z'))
        {
            var fraction = due.AsSpan(20, due.Length - 21);
            if (fraction.IsEmpty || fraction.ContainsAnyExceptInRange('0', '9'))
            {
                deadline = default;
                return false;
            }

            due = due[..19] + "Z";
        }

        return DateTimeOffset.TryParseExact(due, ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm'Z'"],
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out deadline);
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

        return SafeText(field.GetString(), limit);
    }

    internal static string? SafeText(string? text, int limit = 200)
    {
        return !string.IsNullOrWhiteSpace(text) && text.Length <= limit
            && !text.Trim().Equals("[REDACTED]", StringComparison.OrdinalIgnoreCase)
            && !text.Trim().Equals("[COLLAPSED]", StringComparison.OrdinalIgnoreCase)
            && !text.EnumerateRunes().Any(rune => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format)
            ? text : null;
    }
}

internal sealed record MailTrackingField(string Key, string Label, string Value);
