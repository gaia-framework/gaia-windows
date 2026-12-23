using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Models.Conversations
{
    public class LLMSettings
    {
        public int Temperature { get; set; }
        public int MaxTokens { get; set; }
    }

    public class Conversation
    {
        [System.Text.Json.Serialization.JsonNumberHandling(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)]
        public long? PinRevision { get; set; }

        public DateTimeOffset? PinnedAt { get; set; }
        public bool? MessagePagingSupported { get; set; }

        public bool? Fresh { get; set; }

        public string? WorkUpdates { get; set; }

        public DelegationSettings? Delegation { get; set; }
        public Dto.Chat.ToolReference[]? Tools { get; set; }
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        [JsonPropertyName("createdAt")]
        public DateTime Timestamp { get; set; }
        public DateTime? LastActivityAt { get; set; }
        public string? LastActivityType { get; set; }
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long? SummaryVersion { get; set; }
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long? LastReadMessageSequence { get; set; }
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long? LatestMessageSequence { get; set; }
        public bool HasUnread { get; set; }
        public string UserId { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string? ProjectId { get; set; }
        public string? AssistantId { get; set; }
        public LLMSettings? Settings { get; set; }
        public string? Instructions { get; set; }
        public string? Source { get; set; }
        public string? SourceConversationId { get; set; }
    }

    public class ConversationListResponse
    {
        public List<Conversation> Conversations { get; set; } = new();
        public HydrationContinuation Continuation { get; set; } = new();
    }

    public class HydrationContinuation
    {
        public UserEventContinuation UserEvents { get; set; } = new();
    }

    public class UserEventContinuation
    {
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long Cursor { get; set; }
    }
}
