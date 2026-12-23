namespace Gaia.Sdk.Contracts.Dto.Subagents;

public sealed record TeamSummary(int Revision, string Status, string Objective);

public sealed record TeamRole(string Key, string Name, string? AssistantId = null, string? SubagentId = null, int? BindingRevision = null);

public sealed record TeamPreset(string Id, string Name, IReadOnlyList<TeamRole> Roles, int Revision);

public sealed record TeamLimits(int MaxTasks, int MaxDependencies, int MaxAttempts, bool Messaging, int MaxNotes);

public sealed record TeamCapabilities(bool Enabled, bool Messaging, IReadOnlyList<TeamPreset> Presets, TeamLimits? Limits = null);

public sealed record TeamFinding(string Key, string Text, IReadOnlyList<string>? MediaIds = null);

public sealed record TeamInput(string TaskKey, int Revision, string FindingKey);

public sealed record TeamAttempt(int Attempt, string SubagentId, string ChildRunId, string Status,
    IReadOnlyList<TeamInput> Inputs, string? Result = null, string? Reason = null, string? Decision = null,
    string? Instructions = null, int? Revision = null, IReadOnlyList<TeamPrerequisite>? Prerequisites = null)
{
    /// <summary>Completion time in Unix milliseconds, when reported by the board.</summary>
    public long? CompletedAt { get; init; }
}

public sealed record TeamPrerequisite(string Key, int Revision);

public sealed record TeamTask(string Key, string Role, string Instructions, string Acceptance, IReadOnlyList<string> DependsOn,
    int Revision, string State, IReadOnlyList<TeamAttempt> Attempts, string? Reason = null, IReadOnlyList<TeamFinding>? Findings = null,
    bool AllowMessages = false);

public sealed record TeamNote(string Id, string From, string To, string Text, DateTimeOffset CreatedAt,
    DateTimeOffset? DeliveredAt = null)
{
    public string? SenderRunId { get; init; }

    public string? RecipientRunId { get; init; }
}

public sealed record TeamEvent(int Sequence, int Revision, string Kind, string Actor, DateTimeOffset CreatedAt,
    string? TaskKey = null, string? Reason = null, string? ChildRunId = null, int? Attempt = null);

public sealed record TeamEvents(IReadOnlyList<TeamEvent> Items, int? NextCursor = null);

public sealed record TeamBoard(string RootRunId, string Objective, int Revision, string Status, IReadOnlyList<TeamRole> Roles,
    IReadOnlyList<TeamTask> Tasks, int Sequence, IReadOnlyList<TeamNote> Notes, TeamLimits? Limits = null);

public sealed record TeamTaskSpec(string Key, string Role, string Instructions, string Acceptance,
    IReadOnlyList<string> DependsOn, bool AllowMessages = false);

public sealed record TeamPlan(string Objective, IReadOnlyList<TeamRole> Roles, IReadOnlyList<TeamTaskSpec> Tasks);

public sealed record TeamEdit(int ExpectedRevision, IReadOnlyList<TeamRole>? Roles = null, IReadOnlyList<TeamTaskSpec>? Tasks = null);

public sealed record TeamAssignment(int ExpectedTaskRevision, int ExpectedBindingRevision, IReadOnlyList<TeamInput> Inputs);

public sealed record TeamAssignmentReceipt(string Key, int Revision, int Attempt, string SubagentId, string ChildRunId);

public sealed record TeamDecision(int ExpectedTaskRevision, string Decision, string Reason, int? Attempt = null,
    string? ChildRunId = null, IReadOnlyList<TeamFinding>? Findings = null, string? Instructions = null);
