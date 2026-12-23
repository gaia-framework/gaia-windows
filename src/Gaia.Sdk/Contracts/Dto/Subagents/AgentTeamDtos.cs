namespace Gaia.Sdk.Contracts.Dto.Subagents;

public sealed record TeamSummary(int Revision, string Status, string Objective);

public sealed record TeamRole(string Key, string Name, string? AssistantId = null, string? SubagentId = null, int? BindingRevision = null)
{
    public IReadOnlyList<string>? FallbackModels { get; init; }

    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extensions { get; init; }
}

public sealed record TeamPreset(string Id, string Name, IReadOnlyList<TeamRole> Roles, int Revision)
{
    public string? Strategy { get; init; }

    public bool? StrictRoles { get; init; }

    public IReadOnlyList<TeamTaskSpec>? Tasks { get; init; }

    public string? Objective { get; init; }

    public string? ProjectId { get; init; }

    public bool? ShareKnowledge { get; init; }

    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extensions { get; init; }
}

public sealed record TeamLimits(int MaxTasks, int MaxDependencies, int MaxAttempts, bool Messaging, int MaxNotes);

public sealed record TeamCapabilities(bool Enabled, bool Messaging, IReadOnlyList<TeamPreset> Presets, TeamLimits? Limits = null)
{
    public int? CoordinationVersion { get; init; }
}

public sealed record TeamArtifactVersion(string Key, int Version);

public sealed record TeamFinding(string Key, string Text, IReadOnlyList<string>? MediaIds = null)
{
    public IReadOnlyList<string>? ArtifactKeys { get; init; }

    public IReadOnlyList<TeamArtifactVersion>? ArtifactVersions { get; init; }
}

public sealed record TeamArtifact(string Key, int Version, string Title, string Text, IReadOnlyList<string> MediaIds,
    string TaskKey, string ChildRunId, DateTimeOffset CreatedAt);

public sealed record TeamInput(string TaskKey, int Revision, string FindingKey);

public sealed record TeamAttemptRequirements
{
    public string? ExpectedResult { get; init; }
    public TeamResultSchema? ResultSchema { get; init; }
    public int? MaxRequests { get; init; }
    public int? MaxAttempts { get; init; }
    public bool? IndependentReview { get; init; }
    public IReadOnlyList<string>? RequiredFindings { get; init; }
    public IReadOnlyList<string>? RequiredArtifacts { get; init; }
    public IReadOnlyList<string>? Resources { get; init; }
    public IReadOnlyList<string>? ReadResources { get; init; }
}

public sealed record TeamAttempt(int Attempt, string SubagentId, string ChildRunId, string Status,
    IReadOnlyList<TeamInput> Inputs, string? Result = null, string? Reason = null, string? Decision = null,
    string? Instructions = null, int? Revision = null, IReadOnlyList<TeamPrerequisite>? Prerequisites = null)
{
    public string? Role { get; init; }

    public string? Acceptance { get; init; }

    public TeamAttemptRequirements? Requirements { get; init; }

    public long? AdmittedAt { get; init; }

    public long? DecidedAt { get; init; }

    public string? Model { get; init; }

    public string? FallbackReason { get; init; }

    public string? ResultRef { get; init; }

    public bool? ResultTruncated { get; init; }

    /// <summary>Completion time in Unix milliseconds, when reported by the board.</summary>
    public long? CompletedAt { get; init; }
}

public sealed record TeamPrerequisite(string Key, int Revision);

public sealed record TeamResultProperty(string Type);

public sealed record TeamResultSchema(string Type, IReadOnlyDictionary<string, TeamResultProperty> Properties,
    IReadOnlyList<string> Required);

public sealed record TeamTask(string Key, string Role, string Instructions, string Acceptance, IReadOnlyList<string> DependsOn,
    int Revision, string State, IReadOnlyList<TeamAttempt> Attempts, string? Reason = null, IReadOnlyList<TeamFinding>? Findings = null,
    bool AllowMessages = false)
{
    public string? ExpectedResult { get; init; }

    public TeamResultSchema? ResultSchema { get; init; }

    public int? MaxRequests { get; init; }

    public IReadOnlyList<string>? RequiredFindings { get; init; }

    public IReadOnlyList<string>? RequiredArtifacts { get; init; }

    public bool? IndependentReview { get; init; }

    public IReadOnlyList<string>? Resources { get; init; }
    public IReadOnlyList<string>? ReadResources { get; init; }

    public int? MaxAttempts { get; init; }
}

public sealed record TeamNote(string Id, string From, string To, string Text, DateTimeOffset CreatedAt,
    DateTimeOffset? DeliveredAt = null)
{
    public string? Kind { get; init; }

    public string? ReplyTo { get; init; }

    public DateTimeOffset? AcknowledgedAt { get; init; }

    public string? SenderRunId { get; init; }

    public string? RecipientRunId { get; init; }
}

public sealed record TeamEvent(int Sequence, int Revision, string Kind, string Actor, DateTimeOffset CreatedAt,
    string? TaskKey = null, string? Reason = null, string? ChildRunId = null, int? Attempt = null);

public sealed record TeamEvents(IReadOnlyList<TeamEvent> Items, int? NextCursor = null);

public sealed record TeamKnowledgeArtifact(string Key, int Version, string Title, string Text);

public sealed record TeamKnowledge(string RootRunId, string TaskKey, string Key, string Text,
    IReadOnlyList<TeamKnowledgeArtifact> Artifacts);

public sealed record TeamBoard(string RootRunId, string Objective, int Revision, string Status, IReadOnlyList<TeamRole> Roles,
    IReadOnlyList<TeamTask> Tasks, int Sequence, IReadOnlyList<TeamNote> Notes, TeamLimits? Limits = null)
{
    public string? Strategy { get; init; }

    public bool? StrictRoles { get; init; }

    public int? CoordinationVersion { get; init; }

    public IReadOnlyList<TeamKnowledge>? Knowledge { get; init; }

    public IReadOnlyList<TeamArtifact>? Artifacts { get; init; }
}

public sealed record TeamTaskSpec(string Key, string Role, string Instructions, string Acceptance,
    IReadOnlyList<string> DependsOn, bool AllowMessages = false)
{
    public string? ExpectedResult { get; init; }

    public TeamResultSchema? ResultSchema { get; init; }

    public int? MaxRequests { get; init; }

    public IReadOnlyList<string>? RequiredFindings { get; init; }

    public IReadOnlyList<string>? RequiredArtifacts { get; init; }

    public bool? IndependentReview { get; init; }

    public IReadOnlyList<string>? Resources { get; init; }
    public IReadOnlyList<string>? ReadResources { get; init; }

    public int? MaxAttempts { get; init; }

    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extensions { get; init; }
}

public sealed record TeamPlan(string Objective, IReadOnlyList<TeamRole> Roles, IReadOnlyList<TeamTaskSpec> Tasks)
{
    public string? Strategy { get; init; }
}

public sealed record TeamEdit(int ExpectedRevision, IReadOnlyList<TeamRole>? Roles = null, IReadOnlyList<TeamTaskSpec>? Tasks = null)
{
    public string? Strategy { get; init; }
}

public sealed record TeamAssignment(int ExpectedTaskRevision, int ExpectedBindingRevision, IReadOnlyList<TeamInput> Inputs);

public sealed record TeamAssignmentReceipt(string Key, int Revision, int Attempt, string SubagentId, string ChildRunId);

public sealed record TeamDecision(int ExpectedTaskRevision, string Decision, string Reason, int? Attempt = null,
    string? ChildRunId = null, IReadOnlyList<TeamFinding>? Findings = null, string? Instructions = null);
