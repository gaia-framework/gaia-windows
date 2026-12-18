namespace Gaia.Sdk.Activity;

/// <summary>One exact owner destination. An empty scope is personal, never all destinations.</summary>
public sealed record ActivityScope(string? ProjectId = null, string? AssistantId = null);

public sealed record ActivityBriefingItem : ActivityItem
{
    public required string Reason { get; init; }
}

public sealed record ActivityObjective(
    string Id, string Title, IReadOnlyList<string> Milestones, int Completed, string Status,
    IReadOnlyList<string> AssignmentIds, DateTimeOffset? TargetAt = null, string? Next = null)
{
    public string? InsightGoalId { get; init; }
}

public sealed record ActivityRoutine(string Id, string Title, IReadOnlyList<string> Steps, int Uses)
{
    public int? Version { get; init; }

    public bool? Enabled { get; init; }

    public IReadOnlyList<ActivityRoutineParameter>? Parameters { get; init; }

    public IReadOnlyList<ActivityRoutineVersion>? History { get; init; }

    public IReadOnlyList<ActivityRoutineExecution>? Executions { get; init; }
}

public sealed record ActivityRoutineParameter(string Key, string Label, string Kind, string? Value = null);

public sealed record ActivityRoutineVersion(int Version, string Title)
{
    public bool? Enabled { get; init; }

    public IReadOnlyList<ActivityRoutineParameter>? Parameters { get; init; }
}

public sealed record ActivityRoutineExecution(
    string AssignmentId, int Version, string Title, string Status, DateTimeOffset UpdatedAt);

public sealed record ActivityPlanning(bool SuggestPlans, bool AutoReplan, bool SuggestRoutines, int MaxReplans, int Limit);

public sealed record ActivityReliability(int Verified, int Confirmed, int Uncertain, int Failed, int Corrected, int Reversed);

public sealed record ActivityGoalLink(string Id, string Title);

public sealed record ActivityRecommendation(string AssignmentId, int AssignmentRevision, string Title, string Reason);

public sealed record ActivityLesson(
    string Id, string Title, string Detail, string AssignmentId, DateTimeOffset CreatedAt);

public sealed record ActivitySuggestion(string Title, string Detail, string AssignmentId);

/// <summary>An editable preview. No authority to start or resume any work.</summary>
public sealed record ActivityPlan(
    string Id, string Title, IReadOnlyList<string> Steps, IReadOnlyList<string> Explanation,
    IReadOnlyList<string> Preserved, IReadOnlyList<string> Removed, string Permission,
    string? GoalId = null, string? SourceId = null, int? Revision = null, int? ChangeLimit = null);

/// <summary>Top changes and ongoing work in one scope. Reading this view never advances Since.</summary>
public sealed record ActivityContinuity(
    int Revision, DateTimeOffset AsOf, IReadOnlyList<string> Partial, int Total,
    IReadOnlyList<ActivityBriefingItem> Items, string Alerts, bool Learning, IReadOnlyList<ActivityObjective> Goals,
    IReadOnlyList<ActivityRoutine> Routines, IReadOnlyList<ActivityLesson> Lessons, IReadOnlyList<ActivitySuggestion> Suggestions,
    DateTimeOffset? Since = null, ActivityPlan? Plan = null, string? ProposalId = null)
{
    public bool? ContextualAdvice { get; init; }

    public ActivityPlanning? Planning { get; init; }

    public ActivityReliability? Reliability { get; init; }

    public IReadOnlyList<ActivityGoalLink>? LinkableGoals { get; init; }

    public IReadOnlyList<ActivityRecommendation>? Recommendations { get; init; }
}
