using Newtonsoft.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Dto.Chat
{
    public class ChatResponseDto
    {
        [Newtonsoft.Json.JsonIgnore]
        [System.Text.Json.Serialization.JsonIgnore]
        public bool SubagentActivityChanged { get; set; }

        [Newtonsoft.Json.JsonIgnore]
        [System.Text.Json.Serialization.JsonIgnore]
        public RunPauseDto? Pause { get; set; }

        [Newtonsoft.Json.JsonIgnore]
        [System.Text.Json.Serialization.JsonIgnore]
        public string? SettledRunStatus { get; set; }

        [Newtonsoft.Json.JsonProperty("sequence")]
        [System.Text.Json.Serialization.JsonPropertyName("sequence")]
        [System.Text.Json.Serialization.JsonNumberHandling(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)]
        public long? Sequence { get; set; }

        public string? MessageId { get; set; }

        [Newtonsoft.Json.JsonProperty("conversationSources")]
        [System.Text.Json.Serialization.JsonPropertyName("conversationSources")]
        public ConversationSource[]? ConversationSources { get; set; }

        [Newtonsoft.Json.JsonProperty("webSources")]
        [System.Text.Json.Serialization.JsonPropertyName("webSources")]
        public MessageWebSourcesDto? WebSources { get; set; }

        [JsonProperty("role")]
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonProperty("content")]
        [JsonPropertyName("content")]
        public List<MessageContentItem> Content { get; set; } = [];

        [JsonProperty("runId")]
        [JsonPropertyName("runId")]
        public string? RunId { get; set; }

        [JsonProperty("pendingApproval")]
        [JsonPropertyName("pendingApproval")]
        public PendingRunApprovalDto? PendingApproval { get; set; }

        [JsonProperty("latestSequence")]
        [JsonPropertyName("latestSequence")]
        public int? LatestSequence { get; set; }

        [JsonProperty("isIntermediateMessageComplete")]
        [JsonPropertyName("isIntermediateMessageComplete")]
        public bool IsIntermediateMessageComplete { get; set; }

        [JsonProperty("replaceContent")]
        [JsonPropertyName("replaceContent")]
        public bool ReplaceContent { get; set; }

        [JsonProperty("failure")]
        [JsonPropertyName("failure")]
        public RunFailureDto? Failure { get; set; }
    }

    public sealed class RunFailureDto
    {
        public string? RunId { get; set; }
        public string Code { get; set; } = "ai_execution_failed";
        public string Message { get; set; } = "The AI request could not be completed.";
        public bool Retryable { get; set; }
    }
}
