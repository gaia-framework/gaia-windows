namespace Gaia.Sdk.Insights;

/// <summary>Account-wide choices and the goals, signals and updates in one destination.</summary>
public sealed record InsightContinuity(
    int Revision,
    bool RememberFeedback,
    bool SmartCatchUp,
    bool BackgroundInvestigations,
    bool ReviewBehavior,
    IReadOnlyList<InsightGoal> Goals,
    IReadOnlyList<InsightSignal> Signals,
    IReadOnlyList<InsightGroup> Groups,
    IReadOnlyList<string> Reflections)
{
    public IReadOnlyList<InsightSuggestion> Suggestions { get; init; } = [];

    /// <summary>Null when the server does not support situations.</summary>
    public IReadOnlyList<InsightSituation>? Situations { get; init; }

    /// <summary>Account-wide checks per day. Zero pauses background investigation.</summary>
    public int? InvestigationLimit { get; init; }
}

public sealed record InsightSuggestion(string Id, string Text, bool Undo = false)
{
    public string? Effect { get; init; }

    public bool Question { get; init; }

    public string? Evidence { get; init; }
}

public sealed record InsightGoal(string Id, string Title, string State,
    IReadOnlyList<InsightMilestone> Steps, IReadOnlyList<string> Matches);

public sealed record InsightMilestone(string Label, bool Done, string Detail);

public sealed record InsightSignal(string Id, string Kind, string Reason, DateTimeOffset ExpiresAt);

public sealed record InsightGroup(string Title, string Summary, IReadOnlyList<string> ItemIds, bool Urgent);

/// <summary>Omitted options retain their existing values. The account owner opts in to each feature separately.</summary>
public sealed record InsightLearningUpdate(
    bool? RememberFeedback = null,
    bool? SmartCatchUp = null,
    bool? BackgroundInvestigations = null,
    bool? ReviewBehavior = null)
{
    public int? InvestigationLimit { get; init; }
}

/// <summary>Omit the ID when creating a goal. Only the server supplies verification details and matches.</summary>
public sealed record InsightGoalUpdate(string Title, string State, IReadOnlyList<InsightMilestoneUpdate> Steps, string? Id = null);

public sealed record InsightMilestoneUpdate(string Label, bool Done);
