using System.Text.Json.Serialization;

namespace Gaia.Sdk.Activity;

public enum ActivitySection { Now, Monitoring, History }

public sealed record ActivitySummary(int NeedsYou, int Active, DateTimeOffset AsOf, IReadOnlyList<string>? Partial = null);

public sealed record ActivityFeed(
    IReadOnlyList<ActivityItem> Items, string? NextCursor, DateTimeOffset AsOf,
    int NeedsYou, int Active, IReadOnlyList<string> Partial);

/// <summary>Status, source and action values are extensible. Never infer a capability from the status.</summary>
public record ActivityItem
{
    public required string Id { get; init; }

    public required string Source { get; init; }

    public required string SourceId { get; init; }

    public required string Title { get; init; }

    public required string Status { get; init; }

    public string Detail { get; init; } = "";

    public DateTimeOffset UpdatedAt { get; init; }

    public int Revision { get; init; }

    public IReadOnlyList<string> Actions { get; init; } = [];

    public bool NeedsYou { get; init; }

    public string? ConversationId { get; init; }

    public string? ProjectId { get; init; }

    public string? AssistantId { get; init; }

    public DateTimeOffset? NextCheckAt { get; init; }

    public int? Done { get; init; }

    public int? Total { get; init; }

    public int? ChangeLimit { get; init; }

    public int? ChangesUsed { get; init; }
}

/// <summary>Delivery and outcome counts for the signed-in account only.</summary>
public sealed record DelegationMetrics(
    long PendingNotifications, long OldestPendingSeconds, long Retries,
    long DuplicateChangesBlocked, long Completed, long Failed, long Uncertain);

public sealed record DelegationCapabilities(
    bool Enabled, string Mode, bool Context, int MaxSteps, bool Frozen = false,
    int? PolicyRevision = null, bool Reminders = false, bool Drafts = false, bool Workflows = false,
    bool SelectedReminders = false)
{
    public int? DailyChangeLimit { get; init; }

    public int? DailyChangesUsed { get; init; }

    public int? OwnerDailyLimit { get; init; }

    public bool? ContextAllowed { get; init; }

    public bool? ContextAvailable { get; init; }

    public bool Releases { get; init; }

    public IReadOnlyList<string> ReleaseActions { get; init; } = [];

    public bool ResolverAvailable { get; init; }

    public DelegationMetrics? Metrics { get; init; }
}

/// <summary>A null limit explicitly restores the deployment allowance. An omitted context preference is unchanged.</summary>
public sealed record DelegationPolicy(int Revision, bool Frozen,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? OwnerDailyLimit, bool? ContextAllowed = null);

public sealed record DelegationAppointment(string Label, string Title, DateTimeOffset StartsAt);

public sealed record DelegationAppointments(IReadOnlyList<DelegationAppointment> Items, bool Incomplete);

public sealed record AssignmentRevision(string Id, int Revision);

public sealed record DelegationProposal(
    string Objective, string Permission, IReadOnlyList<string> Steps,
    DateTimeOffset? ExpiresAt = null, string? ProjectId = null, string? AssistantId = null, string? GoalId = null,
    AssignmentRevision? Replaces = null)
{
    /// <summary>Maximum writes over the life of this plan. Omit for the planned number of changes.</summary>
    public int? ChangeLimit { get; init; }
}

public sealed record DelegationStep(string Label, string Kind, string Status, string Detail, DateTimeOffset? VerifiedAt,
    int? Version = null, string? ExecutionId = null, DateTimeOffset? AuthorizedAt = null)
{
    public string? Patch { get; init; }

    public IReadOnlyList<int>? DependsOn { get; init; }
}

public sealed record DelegationEvent(DateTimeOffset At, string Message);

public sealed record Assignment : ActivityItem
{
    public required string Objective { get; init; }

    public required string Permission { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public IReadOnlyList<DelegationStep> Steps { get; init; } = [];

    public IReadOnlyList<DelegationEvent> Events { get; init; } = [];

    public string? Result { get; init; }

    public string? GoalId { get; init; }

    public AssignmentRevision? Replaces { get; init; }
}

public sealed record ActivityHandoff(string Code, DateTimeOffset ExpiresAt);

public sealed record ActivitySelection(Guid SelectionId, DateTimeOffset ExpiresAt, string Title);

public sealed record ActivityReference(IReadOnlyList<string> Steps, string? Objective);

public sealed record ActivitySignal(Guid DeviceSessionId, int Sequence, DateTimeOffset ObservedAt,
    string? ProjectId = null, string? AssistantId = null);
