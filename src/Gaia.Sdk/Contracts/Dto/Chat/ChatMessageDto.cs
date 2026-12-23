using Gaia.Sdk.Contracts.Models.Chat;
using Newtonsoft.Json;

namespace Gaia.Sdk.Contracts.Dto.Chat
{
    public class ChatMessageDto
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("role")]
        public string Role { get; set; } = string.Empty;

        [JsonProperty("runId")]
        [System.Text.Json.Serialization.JsonPropertyName("runId")]
        public string? RunId { get; set; }

        [JsonProperty("content")]
        public List<MessageContentItem> Content { get; set; } = [];

        [JsonProperty("conversationId")]
        [System.Text.Json.Serialization.JsonPropertyName("conversationId")]
        public string ConversationId { get; set; } = string.Empty;

        [JsonProperty("realtime")]
        [System.Text.Json.Serialization.JsonPropertyName("realtime")]
        public ChatMessageRealtimeDto? Realtime { get; set; }

        [JsonProperty("voice")]
        [System.Text.Json.Serialization.JsonPropertyName("voice")]
        public ChatMessageVoiceDto? Voice { get; set; }

        [Newtonsoft.Json.JsonProperty("sequence")]
        [System.Text.Json.Serialization.JsonPropertyName("sequence")]
        [System.Text.Json.Serialization.JsonNumberHandling(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)]
        public long? Sequence { get; set; }

        [Newtonsoft.Json.JsonProperty("conversationSources")]
        [System.Text.Json.Serialization.JsonPropertyName("conversationSources")]
        public ConversationSource[]? ConversationSources { get; set; }

        [Newtonsoft.Json.JsonProperty("webSources")]
        [System.Text.Json.Serialization.JsonPropertyName("webSources")]
        public MessageWebSourcesDto? WebSources { get; set; }

        public ChatMessageDto()
        {
        }

        public ChatMessageDto(ChatMessage message)
        {
            Id = message.Id;
            Sequence = message.Sequence;
            ConversationSources = message.ConversationSources?.ToArray();
            RunId = message.RunId;
            Role = message.Role;
            WebSources = message.WebSources?.Clone();
            Content = message.Content;
            ConversationId = message.ConversationId;
            Realtime = message.Realtime;
            Voice = message.Voice;
        }

        public static ChatMessageDto FromChatMessage(ChatMessage chatMessage)
        {
            return new ChatMessageDto(chatMessage);
        }

        public ChatMessage ToChatMessage()
        {
            return new ChatMessage
            {
                Id = Id,
                Sequence = Sequence,
                ConversationSources = ConversationSources?.ToArray(),
                RunId = RunId,
                Role = Role,
                Content = Content,
                WebSources = WebSources?.Clone(),
                ConversationId = ConversationId,
                Realtime = Realtime,
                Voice = Voice,
            };
        }
    }

    public sealed class ChatMessageVoiceDto
    {
        [JsonProperty("sessionId")]
        [System.Text.Json.Serialization.JsonPropertyName("sessionId")]
        public string SessionId { get; set; } = string.Empty;

        [JsonProperty("kind")]
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; set; } = string.Empty;

        [JsonProperty("taskId")]
        [System.Text.Json.Serialization.JsonPropertyName("taskId")]
        public string? TaskId { get; set; }

        [JsonProperty("contextRevision")]
        [System.Text.Json.Serialization.JsonPropertyName("contextRevision")]
        public long? ContextRevision { get; set; }
    }

    public class ChatMessageRealtimeDto
    {
        [JsonProperty("source")]
        [System.Text.Json.Serialization.JsonPropertyName("source")]
        public ChatMessageRealtimeSourceDto? Source { get; set; }
    }

    public class ChatMessageRealtimeSourceDto
    {
        [JsonProperty("sessionId")]
        [System.Text.Json.Serialization.JsonPropertyName("sessionId")]
        public string? SessionId { get; set; }

        [JsonProperty("turnId")]
        [System.Text.Json.Serialization.JsonPropertyName("turnId")]
        public string? TurnId { get; set; }

        [JsonProperty("entryId")]
        [System.Text.Json.Serialization.JsonPropertyName("entryId")]
        public string? EntryId { get; set; }

        [JsonProperty("timelineItemId")]
        [System.Text.Json.Serialization.JsonPropertyName("timelineItemId")]
        public string? TimelineItemId { get; set; }

        [JsonProperty("contentItemId")]
        [System.Text.Json.Serialization.JsonPropertyName("contentItemId")]
        public string? ContentItemId { get; set; }
    }
}
