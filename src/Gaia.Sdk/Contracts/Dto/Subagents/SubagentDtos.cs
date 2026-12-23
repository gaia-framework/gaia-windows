using System.Text.Json.Serialization;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace Gaia.Sdk.Contracts.Dto.Subagents;

public sealed class SubagentDto
{
    public string Id { get; set; } = "";
    public string? Name { get; set; }
    public string ParentRunId { get; set; } = "";
    public string? ParentConversationId { get; set; }
    public List<SubagentProgressReportDto>? Reports { get; set; }
    public string RootRunId { get; set; } = "";
    public string ConversationId { get; set; } = "";
    public string? AssistantId { get; set; }
    public string State { get; set; } = "";
    public string? Assignment { get; set; }
    public string? Task { get; set; }
    public string? LatestUpdate { get; set; }
    public string? CurrentRunStatus { get; set; }
    public string? CurrentRunStatusDetail { get; set; }
    public string? LatestRunStatus { get; set; }
    public string? LatestRunStatusDetail { get; set; }
    public DateTimeOffset? LastActivityAt { get; set; }
    public string? Model { get; set; }
    public string? Instructions { get; set; }
    public string? SharedContext { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? CurrentRunId { get; set; }
    public string? LatestRunId { get; set; }
    public long Revision { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class SpawnSubagentRequest
{
    public required string Name { get; set; }
    public required string Task { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AssistantId { get; set; }
}

public sealed class SubagentRunRequest
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentRunId { get; set; }
    public List<MessageContentInputDto> Content { get; set; } = [];
}

public sealed class SubagentListResponse
{
    public bool? TeamMode { get; set; }

    public TeamSummary? Team { get; set; }

    public List<SubagentDto> Subagents { get; set; } = [];
    public string? NextCursor { get; set; }
}

public sealed class SubagentRunsResponse
{
    public List<RunDto> Runs { get; set; } = [];
    public string? NextCursor { get; set; }
}

public sealed class SubagentProgressReportDto
{
    public string Id { get; set; } = "";
    public string SubagentId { get; set; } = "";
    public string ChildRunId { get; set; } = "";
    public string ParentRunId { get; set; } = "";
    public long Sequence { get; set; }
    public string Message { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}
