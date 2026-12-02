using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Tasks;

public sealed record ScheduledTask
{
    public required string Id { get; init; }
    public required string UserId { get; init; }
    public required string Status { get; init; }
    public required string ExecutionMode { get; init; }
    public required string ConversationRoutingPolicy { get; init; }
    public string? OriginConversationId { get; init; }
    public string? TargetConversationId { get; init; }
    public required TaskSchedule Schedule { get; init; }
    public required JsonObject Payload { get; init; }
    public string[] DeliveryChannels { get; init; } = [];
    public DateTimeOffset? NextTriggerAt { get; init; }
    public DateTimeOffset? LastTriggeredAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public string? LastErrorMessage { get; init; }

    [JsonIgnore]
    public string Text => string.Join("\n\n", (Payload["content"] as JsonArray ?? [])
        .OfType<JsonObject>()
        .Where(part => part["type"]?.GetValue<string>() == "text")
        .Select(part => part["text"]?.GetValue<string>() ?? string.Empty));

    [JsonIgnore]
    public string? ConversationId => TargetConversationId ?? OriginConversationId;

    [JsonIgnore]
    public bool CanEdit => Status is "active" or "paused" or "failed";
}

public sealed record TaskSchedule
{
    public required string Timezone { get; init; }
    public DateTimeOffset? DueAt { get; init; }
    public string? RecurrenceRule { get; init; }
}

public sealed record ScheduledTaskExecution
{
    public required string Id { get; init; }
    public required string Status { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public string? RunId { get; init; }
    public string? ErrorMessage { get; init; }
    public string? SkipReason { get; init; }
}
