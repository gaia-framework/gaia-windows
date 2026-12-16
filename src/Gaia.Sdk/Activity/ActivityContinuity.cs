namespace Gaia.Sdk.Activity;

/// <summary>One exact owner destination. An empty scope is personal, never all destinations.</summary>
public sealed record ActivityScope(string? ProjectId = null, string? AssistantId = null);

public sealed record ActivityBriefingItem : ActivityItem
{
    public required string Reason { get; init; }
}

public sealed record ActivityObjective(
    string Id, string Title, IReadOnlyList<string> Milestones, int Completed, string Status,
    IReadOnlyList<string> AssignmentIds, DateTimeOffset? TargetAt = null, string? Next = null);

public sealed record ActivityRoutine(string Id, string Title, IReadOnlyList<string> Steps, int Uses);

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
    DateTimeOffset? Since = null, ActivityPlan? Plan = null, string? ProposalId = null);
