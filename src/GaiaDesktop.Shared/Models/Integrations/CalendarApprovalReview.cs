using System.Text;
using System.Text.Json;
using System.Globalization;

namespace GaiaDesktop.Shared.Models.Integrations;

public sealed record CalendarApprovalReview(string Text, string? Error)
{
    private const string BeforeKey = "before";
    private const string OccurrenceScope = "occurrence";

    public static CalendarApprovalReview? Create(string toolName, JsonElement? preview)
    {
        var parts = toolName.Split('_');

        if (parts.Length != 3 || parts[1] != "calendar" || parts[0] is not ("google" or "microsoft")
            || parts[2] is not ("create" or "update" or "cancel" or "respond"))
            return null;

        var error = PreviewError(preview, parts);
        var hasScope = preview is { ValueKind: JsonValueKind.Object } scoped && scoped.TryGetProperty("occurrenceScope", out _);

        var meeting = HasAttendees(preview);
        if (parts[2] == "cancel" && meeting && !IsOrganizer(preview!.Value.GetProperty(BeforeKey)))
            error = "Only the organizer can cancel a meeting. Reject this request and use an invitation response to decline instead.";

        var text = new StringBuilder();

        if (error != null)
            text.AppendLine(error);

        text.AppendLine(CultureInfo.InvariantCulture, $"Calendar action: {parts[0]} / {parts[2]}");

        if (parts[2] == "cancel")
            text.AppendLine(meeting ? "Action: Cancel meeting" : "Action: Delete appointment");

        text.AppendLine(CultureInfo.InvariantCulture, $"Account: {Safe(Read(preview, "accountEmail"))} (ID: {Safe(Read(preview, "providerAccountId"))})");
        text.AppendLine(CultureInfo.InvariantCulture, $"Calendar: {Safe(Read(preview, "calendarName"))} (ID: {Safe(Read(preview, "calendarId"))})");
        text.AppendLine("Dates: timed values retain their offset and provider time zone; all-day end dates are exclusive.");

        if (parts[2] == "create")
            text.AppendLine("Creation: when recurrence is present, this creates a new series; it is not limited to one occurrence.");
        else if (!hasScope && error == null)
            text.AppendLine("Scope: single appointment before this change.");

        AppendEventFields(text, preview);

        return new(text.ToString().TrimEnd(), error);
    }

    private static void AppendEventFields(StringBuilder text, JsonElement? preview)
    {
        if (preview is { ValueKind: JsonValueKind.Object } payload)
            foreach (var field in payload.EnumerateObject().Where(field =>
                field.Name is not ("accountEmail" or "providerAccountId" or "calendarName" or "calendarId" or "provider" or "operation")))
                Append(text, field.Name, field.Value);
    }

    private static string? Read(JsonElement? preview, string key) => preview is { ValueKind: JsonValueKind.Object } value
        && value.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;

    private static bool HasAttendees(JsonElement? preview)
    {
        return preview is { ValueKind: JsonValueKind.Object } eventPayload && eventPayload.TryGetProperty(BeforeKey, out var existing)
            && existing.ValueKind == JsonValueKind.Object && existing.TryGetProperty("attendees", out var attendees)
            && attendees.ValueKind == JsonValueKind.Array && attendees.GetArrayLength() > 0;
    }

    private static bool IsOrganizer(JsonElement before)
    {
        return !before.TryGetProperty("organizer", out var organizer) ||
            (organizer.ValueKind == JsonValueKind.Object && organizer.TryGetProperty("self", out var self) &&
             self.ValueKind == JsonValueKind.True);
    }

    private static string? PreviewError(JsonElement? preview, string[] parts)
    {
        var error = preview is not { ValueKind: JsonValueKind.Object }
            || Read(preview, "provider") != parts[0] || Read(preview, "operation") != parts[2]
            || !CalendarApprovalPreviewPolicy.IsComplete(preview.Value, parts[2])
            ? "Calendar preview is incomplete or does not match this tool's provider, action or identity. Reject this request and ask for a new preview."
            : null;

        if (HasUnsupportedScope(parts[0], parts[2], preview))
            error = "Calendar preview has an unsupported scope for the original event. Recurring instances require occurrence and recurring series require series. Single Microsoft appointments and creation must omit scope. Reject this request and ask for a new preview.";

        if (preview is { ValueKind: JsonValueKind.Object } checkedPayload && checkedPayload.TryGetProperty(BeforeKey, out var before)
            && before.ValueKind == JsonValueKind.Object && before.TryGetProperty("truncatedFields", out var truncated)
            && (truncated.ValueKind != JsonValueKind.Array || truncated.GetArrayLength() > 0))
            error = "Calendar preview omits original event fields. Reject this request and ask for a complete preview.";

        return error;
    }

    private static bool HasUnsupportedScope(string provider, string operation, JsonElement? preview)
    {
        if (preview is not { ValueKind: JsonValueKind.Object } payload)
            return false;

        var hasScope = payload.TryGetProperty("occurrenceScope", out var field);

        if (operation == "create")
            return hasScope;

        var scope = field.ValueKind == JsonValueKind.String ? field.GetString() : null;

        if (hasScope && scope is not (OccurrenceScope or "series"))
            return true;

        if (scope == OccurrenceScope && payload.TryGetProperty("changes", out var changes)
            && changes.ValueKind == JsonValueKind.Object && changes.TryGetProperty("recurrence", out _))
            return true;

        if (!payload.TryGetProperty(BeforeKey, out var before) || before.ValueKind != JsonValueKind.Object)
            return true;

        return ConflictsWithOriginal(before, provider, hasScope, scope);
    }

    private static bool ConflictsWithOriginal(JsonElement before, string provider, bool hasScope, string? scope)
    {
        var hasInstanceId = before.TryGetProperty("recurringEventId", out var instanceId);
        var hasRecurrence = before.TryGetProperty("recurrence", out var recurrence);

        if (hasInstanceId && instanceId.ValueKind != JsonValueKind.String)
            return true;

        if (hasRecurrence && recurrence.ValueKind != JsonValueKind.Array)
            return true;

        var instance = hasInstanceId && !string.IsNullOrEmpty(instanceId.GetString());

        if (instance)
            return hasRecurrence || scope != OccurrenceScope;

        if (hasRecurrence)
            return scope != "series";

        return provider == "microsoft" ? hasScope : scope == OccurrenceScope;
    }

    private static void Append(StringBuilder text, string path, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Any())
        {
            foreach (var field in value.EnumerateObject())
                Append(text, path + " / " + field.Name, field.Value);

            return;
        }

        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0)
        {
            var index = 0;

            foreach (var item in value.EnumerateArray())
                Append(text, path + $" [{++index}]", item);

            return;
        }

        var label = path.Replace("before / ", "Before / ", StringComparison.Ordinal)
            .Replace("changes / ", "After / ", StringComparison.Ordinal)
            .Replace("dateTime", "date/time (offset retained)", StringComparison.Ordinal)
            .Replace("originalTimeZone", "original provider time zone (descriptive Windows/IANA metadata)", StringComparison.Ordinal)
            .Replace("timeZone", "time zone (canonical IANA/UTC)", StringComparison.Ordinal)
            .Replace("sendUpdates", "Attendee notifications", StringComparison.Ordinal);

        if (path.EndsWith("end / date", StringComparison.Ordinal))
            label += " (exclusive all-day end)";
        else if (path.EndsWith("start / date", StringComparison.Ordinal))
            label += " (all-day start)";

        text.AppendLine(CultureInfo.InvariantCulture, $"{Safe(label)}: {(value.ValueKind == JsonValueKind.String ? Safe(value.GetString()) : value.GetRawText())}");
    }

    private static string Safe(string? value) => (value ?? "").Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);
}
