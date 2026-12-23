using Gaia.Sdk.Contracts.Dto.Chat;
using Newtonsoft.Json;
using System;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Chat
{
    public class ChatMessage
    {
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

        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("roles")]
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonProperty("runId")]
        [System.Text.Json.Serialization.JsonPropertyName("runId")]
        public string? RunId { get; set; }

        [JsonProperty("content")]
        [JsonPropertyName("content")]
        public List<MessageContentItem> Content { get; set; } = [];

        [JsonProperty("conversationId")]
        [JsonPropertyName("conversationId")]
        public string ConversationId { get; set; } = string.Empty;

        [JsonProperty("voice")]
        [JsonPropertyName("voice")]
        public ChatMessageVoiceDto? Voice { get; set; }

        [JsonProperty("realtime")]
        [JsonPropertyName("realtime")]
        public ChatMessageRealtimeDto? Realtime { get; set; }
    }
}
