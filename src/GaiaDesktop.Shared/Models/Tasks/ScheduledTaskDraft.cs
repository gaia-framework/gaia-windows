using System.Globalization;
using System.Text.Json.Nodes;

using Gaia.Sdk.Contracts.Models.Tasks;

namespace GaiaDesktop.Shared.Models.Tasks;

public sealed class ScheduledTaskDraft
{
    private const string ModelKey = "model";

    public string Kind { get; set; } = "message";
    public string Text { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Timezone { get; set; } = DefaultTimezone();
    public DateTime LocalDateTime { get; set; } = DateTime.Now.AddHours(1);
    public string Repeat { get; set; } = "once";
    public int Weekday { get; set; } = 1;
    public string Cron { get; set; } = "0 0 9 * * *";
    public bool ExistingConversation { get; set; }
    public string ConversationId { get; set; } = string.Empty;

    public static ScheduledTaskDraft FromTask(ScheduledTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        return new ScheduledTaskDraft
        {
            Kind = task.ExecutionMode,
            Text = task.Text,
            Model = task.Payload[ModelKey]?.GetValue<string>() ?? string.Empty,
            Timezone = task.Schedule.Timezone,
            LocalDateTime = task.Schedule.DueAt is { } due
                ? TimeZoneInfo.ConvertTime(due, TimeZoneInfo.FindSystemTimeZoneById(task.Schedule.Timezone)).DateTime
                : DateTime.Today.AddHours(9),
            Repeat = task.Schedule.RecurrenceRule is null ? "once" : "custom",
            Cron = task.Schedule.RecurrenceRule ?? "0 0 9 * * *",
            ExistingConversation = task.ConversationRoutingPolicy == "reply_to_origin",
            ConversationId = task.OriginConversationId ?? string.Empty,
        };
    }

    public JsonObject CreateRequest()
    {
        ValidateText();
        if (ExistingConversation && string.IsNullOrWhiteSpace(ConversationId))
            throw new InvalidOperationException("Choose an existing conversation.");

        var payload = new JsonObject { ["kind"] = Kind, ["content"] = Content() };
        if (Kind == "run" && !string.IsNullOrWhiteSpace(Model)) payload[ModelKey] = Model;

        var request = new JsonObject
        {
            ["executionMode"] = Kind,
            ["payload"] = payload,
            ["schedule"] = ScheduleRequest(),
            ["conversationRoutingPolicy"] = ExistingConversation ? "reply_to_origin" : "dedicated_conversation",
            ["deliveryChannels"] = new JsonArray("conversation"),
        };
        if (ExistingConversation) request["conversationId"] = ConversationId;

        return request;
    }

    public JsonObject UpdateRequest(ScheduledTask original, ScheduledTask latest)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(latest);
        if (!latest.CanEdit) throw new InvalidOperationException("This task is no longer editable. Refresh Tasks.");

        var initial = FromTask(original);
        var current = FromTask(latest);
        var update = new JsonObject();
        var schedule = ScheduleRequest();
        var changedSchedule = !JsonNode.DeepEquals(schedule, initial.ScheduleRequest());

        if (changedSchedule && original.Schedule != latest.Schedule)
            throw new InvalidOperationException("The schedule changed elsewhere. Reopen Edit to review the latest task.");

        CheckConflict("text", initial.Text, current.Text, Text);
        CheckConflict(ModelKey, initial.Model, current.Model, Model);

        if (changedSchedule) update["schedule"] = schedule;
        if (Text != initial.Text || Model != initial.Model)
        {
            var payload = (JsonObject)latest.Payload.DeepClone();
            if (Text != initial.Text)
            {
                ValidateText();
                UpdateText(payload);
            }

            if (Kind == "run" && Model != initial.Model)
            {
                if (string.IsNullOrWhiteSpace(Model)) payload.Remove(ModelKey);
                else payload[ModelKey] = Model;
            }
            update["payload"] = payload;
        }

        return update;
    }

    private JsonObject ScheduleRequest()
    {
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(Timezone);
        }
        catch (TimeZoneNotFoundException)
        {
            throw new InvalidOperationException("Enter a valid timezone, such as America/New_York or UTC.");
        }

        if (Repeat == "once")
            return new JsonObject
            {
                ["timezone"] = Timezone,
                ["localDateTime"] = LocalDateTime.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture),
            };

        var prefix = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"0 {LocalDateTime.Minute} {LocalDateTime.Hour}");
        var rule = Repeat switch
        {
            "daily" => $"{prefix} * * *",
            "weekdays" => $"{prefix} * * 1-5",
            "weekly" => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{prefix} * * {Weekday}"),
            _ => Cron.Trim(),
        };
        if (string.IsNullOrWhiteSpace(rule)) throw new InvalidOperationException("Enter a cron schedule.");

        return new JsonObject { ["timezone"] = Timezone, ["recurrenceRule"] = rule };
    }

    private JsonArray Content() => [new JsonObject { ["type"] = "text", ["text"] = Text.Trim() }];

    private void UpdateText(JsonObject payload)
    {
        if (payload["content"] is not JsonArray content)
            throw new InvalidOperationException("This task's content cannot be safely edited here.");

        var textParts = content.OfType<JsonObject>()
            .Where(part => part["type"]?.GetValue<string>() == "text")
            .ToList();

        if (textParts.Count == 1)
        {
            textParts[0]["text"] = Text.Trim();
            return;
        }

        if (textParts.Count == 0)
        {
            content.Add(new JsonObject { ["type"] = "text", ["text"] = Text.Trim() });
            return;
        }

        if (textParts.Count != content.Count || textParts.Any(part => part.Any(field => field.Key is not ("type" or "text"))))
            throw new InvalidOperationException("This task has multiple text parts with attachments or metadata. Its text cannot be safely edited here; other settings can still be changed.");

        payload["content"] = Content();
    }

    private void ValidateText()
    {
        if (string.IsNullOrWhiteSpace(Text)) throw new InvalidOperationException("Enter a reminder or instructions.");
    }

    private static void CheckConflict(string field, string original, string latest, string edited)
    {
        if (edited != original && latest != original && latest != edited)
            throw new InvalidOperationException($"The {field} changed elsewhere. Reopen Edit to review the latest task.");
    }

    private static string DefaultTimezone()
    {
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana : TimeZoneInfo.Local.Id;
    }
}
