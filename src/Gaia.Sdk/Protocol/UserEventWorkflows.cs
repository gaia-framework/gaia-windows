using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Protocol;

public sealed record UserEventOrigin(string? OriginatorUserId, string? ClientMutationId);

public sealed record UserConversationSummary(string Id, string Title, string UserId, string Model, string? CreatedAt,
    string? LastActivityAt, string? LastActivityType, long? SummaryVersion, long? LastReadMessageSequence,
    long? LatestMessageSequence, bool? HasUnread, JsonElement? Settings, string? AssistantId, string? ProjectId,
    JsonElement[]? Tools, string? Source, string? SourceConversationId)
{
    public long? PinRevision { get; init; }
    public DateTimeOffset? PinnedAt { get; init; }
    public bool? MessagePagingSupported { get; init; }
}

public sealed record UserEventPayload(string? ProjectId, string? ConversationId, string? Reason,
    UserConversationSummary? Summary, UserEventOrigin? Origin, string? NotificationId, NotificationItem? Notification,
    bool? Read, bool? Archived, bool? Deleted, long? UpdatedCount, long? UnreadCount, string? UpdatedAt)
{
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed record UserEvent(string Type, long Sequence, UserEventPayload Payload, string? Id, string? UserId,
    string? Family, string? AggregateType, string? AggregateId, int? PayloadVersion, string? OccurredAt, string? CreatedAt);

public sealed record UserStreamEvent(string Name, long Cursor, UserEvent Event);

public static class UserEventWorkflows
{
    /// <summary>Resume after the last processed cursor. Cancellation or ending enumeration closes the response.</summary>
    public static async IAsyncEnumerable<UserStreamEvent> StreamUserEventsAsync(this GaiaProtocolClient client, long? after = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var response = await client.UsersStreamEventsAsync(after, cancellationToken: cancellationToken);
        await foreach (var item in ServerEvent.ReadAsync(response.Content, cancellationToken))
        {
            if (string.IsNullOrEmpty(item.Name)) continue;
            var data = JsonSerializer.Deserialize<UserEvent>(item.Data, GaiaJson.Options) ?? throw new JsonException("Missing user event.");
            yield return new(item.Name, item.Sequence ?? data.Sequence, data);
        }
    }
}
