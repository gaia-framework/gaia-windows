using System.Globalization;
using System.Text.Json;

namespace GaiaDesktop.Shared.Models.Integrations;

internal static class CalendarApprovalPreviewPolicy
{
    private const string DateTimeKey = "dateTime";
    private const string StartKey = "start";

    private static readonly string[] IdentityFields = ["providerAccountId", "accountEmail", "calendarId", "calendarName"];

    public static bool IsComplete(JsonElement preview, string operation)
    {
        if (!IdentityFields.All(key => HasText(preview, key)))
            return false;

        var digest = Text(preview, "digest");

        if (digest is not { Length: 64 } || !digest.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f'))
            return false;

        var notifications = Text(preview, "sendUpdates");

        if (notifications is not ("all" or "externalOnly" or "none")
            || Text(preview, "provider") == "microsoft" && notifications == "externalOnly")
            return false;

        if (!preview.TryGetProperty("changes", out var changes) || !CompleteChanges(changes, operation, Text(preview, "provider")!))
            return false;

        return operation == "create"
            ? !preview.TryGetProperty("before", out _) && !preview.TryGetProperty("eventId", out _)
                && !preview.TryGetProperty("expectedVersion", out _) && CompleteRange(changes)
            : CompleteBefore(preview, operation, changes);
    }

    private static bool CompleteBefore(JsonElement preview, string operation, JsonElement changes)
    {
        if (!HasText(preview, "eventId") || !HasText(preview, "expectedVersion")
            || !preview.TryGetProperty("before", out var before) || before.ValueKind != JsonValueKind.Object)
            return false;

        if (Text(before, "id") != Text(preview, "eventId") || Text(before, "calendarId") != Text(preview, "calendarId")
            || Text(before, "version") != Text(preview, "expectedVersion") || !HasString(before, "title")
            || !CompleteRange(before) || !before.TryGetProperty("attendees", out var attendees) || !CompleteAttendees(attendees))
            return false;

        if (operation == "cancel" && attendees.GetArrayLength() > 0
            && (!before.TryGetProperty("organizer", out var organizer) || organizer.ValueKind != JsonValueKind.Object
                || !organizer.TryGetProperty("self", out var self) || self.ValueKind != JsonValueKind.True))
            return false;

        if (operation != "update")
            return true;

        var start = changes.TryGetProperty(StartKey, out var changedStart) ? changedStart : before.GetProperty(StartKey);
        var end = changes.TryGetProperty("end", out var changedEnd) ? changedEnd : before.GetProperty("end");

        return CompleteRange(start, end);
    }

    private static bool CompleteChanges(JsonElement changes, string operation, string provider)
    {
        if (changes.ValueKind != JsonValueKind.Object)
            return false;

        var fields = changes.EnumerateObject().ToArray();

        if (operation == "cancel")
            return fields.Length == 0;

        if (operation == "respond")
            return fields.Length == 1 && Text(changes, "responseStatus") is "accepted" or "declined" or "tentative";

        if (fields.Length == 0 || operation == "create" && !HasText(changes, "summary"))
            return false;

        if (!fields.All(field => CompleteChange(field, provider)))
            return false;

        return operation != "create" || !changes.TryGetProperty("isReminderOn", out var enabled)
            || enabled.ValueKind != JsonValueKind.True || changes.TryGetProperty("reminderMinutesBeforeStart", out _);
    }

    private static bool CompleteChange(JsonProperty field, string provider) => field.Name switch
    {
        "summary" => field.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(field.Value.GetString()),
        "description" or "location" => field.Value.ValueKind == JsonValueKind.String,
        StartKey or "end" => CompleteTime(field.Value, requireZone: true),
        "attendees" => CompleteAttendees(field.Value),
        "recurrence" => field.Value.ValueKind == JsonValueKind.Array && field.Value.GetArrayLength() == 1
            && field.Value[0].ValueKind == JsonValueKind.String && field.Value[0].GetString()!.StartsWith("RRULE:", StringComparison.Ordinal),
        "reminders" when provider == "google" => CompleteReminders(field.Value),
        "isReminderOn" when provider == "microsoft" => field.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "reminderMinutesBeforeStart" when provider == "microsoft" => ReminderMinutes(field.Value),
        _ => false,
    };

    private static bool CompleteReminders(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("useDefault", out var useDefault))
            return false;

        if (useDefault.ValueKind == JsonValueKind.True)
            return !value.TryGetProperty("overrides", out _);

        return useDefault.ValueKind == JsonValueKind.False && value.TryGetProperty("overrides", out var overrides)
            && overrides.ValueKind == JsonValueKind.Array && overrides.GetArrayLength() <= 5
            && overrides.EnumerateArray().All(item => item.ValueKind == JsonValueKind.Object
                && Text(item, "method") is "email" or "popup" && item.TryGetProperty("minutes", out var minutes) && ReminderMinutes(minutes));
    }

    private static bool ReminderMinutes(JsonElement value) => value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out var minutes) && minutes is >= 0 and <= 40320;

    private static bool CompleteAttendees(JsonElement value) => value.ValueKind == JsonValueKind.Array
        && value.GetArrayLength() <= 100 && value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.Object && HasText(item, "email"));

    private static bool CompleteRange(JsonElement value) => value.TryGetProperty(StartKey, out var start)
        && value.TryGetProperty("end", out var end) && CompleteRange(start, end);

    private static bool CompleteRange(JsonElement start, JsonElement end)
    {
        if (!CompleteTime(start, requireZone: false) || !CompleteTime(end, requireZone: false))
            return false;

        var allDay = start.TryGetProperty("date", out var date);

        if (allDay != end.TryGetProperty("date", out var endDate))
            return false;

        return allDay
            ? DateOnly.ParseExact(date.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture) < DateOnly.ParseExact(endDate.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : DateTimeOffset.Parse(Text(start, DateTimeKey)!, CultureInfo.InvariantCulture) < DateTimeOffset.Parse(Text(end, DateTimeKey)!, CultureInfo.InvariantCulture);
    }

    private static bool CompleteTime(JsonElement value, bool requireZone)
    {
        if (value.ValueKind != JsonValueKind.Object)
            return false;

        if (value.TryGetProperty("date", out var date))
            return date.ValueKind == JsonValueKind.String
            && !value.TryGetProperty(DateTimeKey, out _) && DateOnly.TryParseExact(date.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

        var instant = Text(value, DateTimeKey);
        var hasOffset = instant != null && (instant.EndsWith('Z') || instant.Length >= 6 && instant[^6] is '+' or '-' && instant[^3] == ':');

        return hasOffset && DateTimeOffset.TryParse(instant, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            && (!requireZone || HasText(value, "timeZone"));
    }

    private static string? Text(JsonElement value, string key) => HasString(value, key) ? value.GetProperty(key).GetString() : null;

    private static bool HasString(JsonElement value, string key) => value.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String;

    private static bool HasText(JsonElement value, string key) => !string.IsNullOrWhiteSpace(Text(value, key));
}
