using System.Text.Json.Serialization;
using System.Text.Json;
using Gaia.Sdk.Contracts.Models.Chat;

namespace Gaia.Sdk.Contracts.Dto.Chat
{
    public sealed record ImageEditSelection(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("maskMediaId")] string MaskMediaId,
        [property: JsonPropertyName("maskSourceMediaId")] string MaskSourceMediaId);

    /// <summary>Optional per-run execution and review controls. Range endpoints are in seconds.</summary>
    public sealed record VideoUnderstandingOptions
    {
        [JsonPropertyName("execution"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Execution { get; init; }

        [JsonPropertyName("review"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Review { get; init; }

        [JsonPropertyName("startSeconds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? StartSeconds { get; init; }

        [JsonPropertyName("endSeconds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? EndSeconds { get; init; }
    }

    public sealed record AudioUnderstandingOptions(
        [property: JsonPropertyName("startSeconds")] double StartSeconds,
        [property: JsonPropertyName("endSeconds")] double EndSeconds)
    {
        [JsonPropertyName("review")]
        public string Review { get; } = "range";
    }

    public class CreateRunRequestDto
    {
        [JsonPropertyName("conversationId")]
        public string ConversationId { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public List<MessageContentInputDto> Content { get; set; } = new();

        [JsonPropertyName("model")]
        public string? Model { get; set; }

        [JsonPropertyName("imageEditSelection"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ImageEditSelection? ImageEditSelection { get; set; }

        [JsonPropertyName("videoUnderstanding"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public VideoUnderstandingOptions? VideoUnderstanding { get; set; }

        [JsonPropertyName("audioUnderstanding"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public AudioUnderstandingOptions? AudioUnderstanding { get; set; }

        [JsonPropertyName("fastMode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool FastMode { get; set; }

        [JsonPropertyName("instructions")]
        public string? Instructions { get; set; }

        [JsonPropertyName("tools")]
        public ToolReference[]? Tools { get; set; }

        [JsonPropertyName("settings")]
        public DefaultChatSettings? Settings { get; set; }

        [JsonPropertyName("computerId")]
        public string? ComputerId { get; set; }

        [JsonPropertyName("workspaceIds")]
        public IReadOnlyList<string>? WorkspaceIds { get; set; }

        [JsonPropertyName("providerStreamingEnabled")]
        public bool? ProviderStreamingEnabled { get; set; }
    }

    public class CreateRunResponseDto
    {
        [JsonPropertyName("runId")]
        public string RunId { get; set; } = string.Empty;

        [JsonPropertyName("conversationId")]
        public string ConversationId { get; set; } = string.Empty;

        [JsonPropertyName("triggerMessageId")]
        public string? TriggerMessageId { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;
    }

    public class RunDto
    {
        public string? Origin { get; set; }
        public string? WatcherId { get; set; }
        public string? WatcherCheckId { get; set; }
        public string? WorkflowRunId { get; set; }
        public string? WorkflowStepId { get; set; }
        public string? WorkflowOperationId { get; set; }
        public string? ParentRunId { get; set; }
        public string? RootRunId { get; set; }
        public string? SubagentId { get; set; }
        // Keep wire timestamps as strings so malformed optional timing cannot break chat deserialization.
        [JsonPropertyName("createdAt")]
        public string? CreatedAt { get; set; }

        [JsonPropertyName("completedAt")]
        public string? CompletedAt { get; set; }

        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("conversationId")]
        public string ConversationId { get; set; } = string.Empty;

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public DateTimeOffset? CreatedTimestamp => ParseTimestamp(CreatedAt);

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public DateTimeOffset? CompletedTimestamp => ParseTimestamp(CompletedAt);

        private static DateTimeOffset? ParseTimestamp(string? value) =>
            DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var time) ? time : null;

        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("statusDetail")]
        public string? StatusDetail { get; set; }

        [JsonPropertyName("resultMessageId")]
        public string? ResultMessageId { get; set; }

        [JsonPropertyName("triggerMessageId")]
        public string? TriggerMessageId { get; set; }

        [JsonPropertyName("errorMessage")]
        public string? ErrorMessage { get; set; }

        [JsonPropertyName("errorCode")]
        public string? ErrorCode { get; set; }

        [JsonPropertyName("errorRetryable")]
        public bool? ErrorRetryable { get; set; }
    }

    public class RunRecoveryPartialMessageDto
    {
        [Newtonsoft.Json.JsonProperty("conversationSources")]
        [System.Text.Json.Serialization.JsonPropertyName("conversationSources")]
        public ConversationSource[]? ConversationSources { get; set; }

        [Newtonsoft.Json.JsonProperty("webSources")]
        [System.Text.Json.Serialization.JsonPropertyName("webSources")]
        public MessageWebSourcesDto? WebSources { get; set; }

        [JsonPropertyName("messageId")]
        public string? MessageId { get; set; }

        [JsonPropertyName("contentItems")]
        public List<MessageContentItem>? ContentItems { get; set; }
    }

    public sealed class VoiceClarificationAnswerFailureDto
    {
        [JsonPropertyName("commandId")]
        public string CommandId { get; set; } = "";
    }

    public sealed class VoiceClarificationContextDto
    {
        [JsonPropertyName("sessionId")]
        public string SessionId { get; set; } = "";

        [JsonPropertyName("taskId")]
        public string TaskId { get; set; } = "";

        [JsonPropertyName("taskRevision")]
        public int TaskRevision { get; set; }

        [JsonPropertyName("holdId")]
        public string HoldId { get; set; } = "";

        [JsonPropertyName("question")]
        public string Question { get; set; } = "";

        [JsonPropertyName("answerFailure")]
        public VoiceClarificationAnswerFailureDto? AnswerFailure { get; set; }

        [JsonIgnore]
        public string Identity => $"{SessionId}/{TaskId}/{TaskRevision}/{HoldId}";

        [JsonIgnore]
        public bool IsValid => !string.IsNullOrWhiteSpace(SessionId) && !string.IsNullOrWhiteSpace(TaskId) && TaskRevision > 0 && !string.IsNullOrWhiteSpace(HoldId) && !string.IsNullOrWhiteSpace(Question);
    }

    public class RunRecoveryResponseDto
    {
        [JsonPropertyName("voiceContext")]
        public VoiceClarificationContextDto? VoiceContext { get; set; }

        [JsonPropertyName("runId")]
        public string RunId { get; set; } = string.Empty;

        [JsonPropertyName("conversationId")]
        public string ConversationId { get; set; } = string.Empty;

        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("statusDetail")]
        public string? StatusDetail { get; set; }

        [JsonPropertyName("latestSequence")]
        public int LatestSequence { get; set; }

        [JsonPropertyName("partialMessage")]
        public RunRecoveryPartialMessageDto? PartialMessage { get; set; }

        [JsonPropertyName("resultMessageId")]
        public string? ResultMessageId { get; set; }

        [JsonPropertyName("errorMessage")]
        public string? ErrorMessage { get; set; }

        [JsonPropertyName("errorCode")]
        public string? ErrorCode { get; set; }

        [JsonPropertyName("errorRetryable")]
        public bool? ErrorRetryable { get; set; }

        [JsonPropertyName("pendingApproval")]
        public PendingRunApprovalDto? PendingApproval { get; set; }
    }

    public class RunResultResponseDto
    {
        [JsonPropertyName("runId")]
        public string RunId { get; set; } = string.Empty;

        [JsonPropertyName("status")]
        public string Status { get; set; } = string.Empty;

        [JsonPropertyName("message")]
        public ChatMessageDto? Message { get; set; }

        [JsonPropertyName("errorMessage")]
        public string? ErrorMessage { get; set; }

        [JsonPropertyName("errorCode")]
        public string? ErrorCode { get; set; }

        [JsonPropertyName("errorRetryable")]
        public bool? ErrorRetryable { get; set; }
    }

    public class PendingRunApprovalDto
    {
        [JsonPropertyName("approvalRequestId")]
        public string ApprovalRequestId { get; set; } = string.Empty;

        [JsonPropertyName("checkpointId")]
        public string CheckpointId { get; set; } = string.Empty;

        [JsonPropertyName("summary")]
        public string Summary { get; set; } = string.Empty;

        [JsonPropertyName("status")]
        public string Status { get; set; } = "pending";

        [JsonPropertyName("createdAt")]
        public string CreatedAt { get; set; } = string.Empty;

        [JsonPropertyName("gatedToolCalls")]
        public List<RunApprovalGatedToolCallDto> GatedToolCalls { get; set; } = new();

        [JsonPropertyName("completedToolCalls")]
        public List<RunApprovalCompletedToolCallDto>? CompletedToolCalls { get; set; }
    }

    public class RunApprovalGatedToolCallDto
    {
        [JsonPropertyName("providerCallId")]
        public string ProviderCallId { get; set; } = string.Empty;

        [JsonPropertyName("toolName")]
        public string ToolName { get; set; } = string.Empty;

        [JsonPropertyName("toolArgumentsHash")]
        public string? ToolArgumentsHash { get; set; }

        [JsonPropertyName("summary")]
        public string Summary { get; set; } = string.Empty;

        [JsonPropertyName("approvalCategory")]
        public string? ApprovalCategory { get; set; }

        [JsonPropertyName("displayArguments")]
        public ToolArgumentDisplayDto? DisplayArguments { get; set; }

        [JsonPropertyName("requestedPayloadPreview")]
        public JsonElement? RequestedPayloadPreview { get; set; }
    }

    public class RunApprovalCompletedToolCallDto
    {
        [JsonPropertyName("providerCallId")]
        public string ProviderCallId { get; set; } = string.Empty;

        [JsonPropertyName("toolName")]
        public string ToolName { get; set; } = string.Empty;

        [JsonPropertyName("executionStatus")]
        public string ExecutionStatus { get; set; } = string.Empty;

        [JsonPropertyName("displayArguments")]
        public ToolArgumentDisplayDto? DisplayArguments { get; set; }

        [JsonPropertyName("requestedPayloadPreview")]
        public JsonElement? RequestedPayloadPreview { get; set; }

        [JsonPropertyName("outputPreview")]
        public JsonElement? OutputPreview { get; set; }

        [JsonPropertyName("errorPreview")]
        public JsonElement? ErrorPreview { get; set; }
    }

    public class ToolArgumentDisplayDto
    {
        [JsonPropertyName("value")]
        public JsonElement Value { get; set; }

        [JsonPropertyName("redactions")]
        public List<ToolArgumentRedactionDto> Redactions { get; set; } = new();

        [JsonPropertyName("collapsed")]
        public List<ToolArgumentCollapsedFieldDto> Collapsed { get; set; } = new();
    }

    public class ToolArgumentRedactionDto
    {
        [JsonPropertyName("path")]
        public string Path { get; set; } = string.Empty;

        [JsonPropertyName("reason")]
        public string Reason { get; set; } = string.Empty;
    }

    public class ToolArgumentCollapsedFieldDto
    {
        [JsonPropertyName("path")]
        public string Path { get; set; } = string.Empty;

        [JsonPropertyName("label")]
        public string? Label { get; set; }

        [JsonPropertyName("reason")]
        public string Reason { get; set; } = string.Empty;
    }
}
