using System.Text.Json.Serialization;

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

    /// <summary>Absent on servers without contextual spoken briefings and goal planning.</summary>
    public bool? SpokenBriefings { get; init; }

    public string? BriefingLength { get; init; }

    /// <summary>The shared Insights zone. Null when continuity does not offer zone editing.</summary>
    public string? TimeZone { get; init; }

    /// <summary>Account planning hours in the saved time zone. Null on servers without this feature.</summary>
    public IReadOnlyList<InsightWorkday>? WorkSchedule { get; init; }

    public bool? ContextualPlanning { get; init; }

    public InsightEvaluation? Evaluation { get; init; }
}

public sealed record InsightSuggestion(string Id, string Text, bool Undo = false)
{
    public string? Effect { get; init; }

    public bool Question { get; init; }

    public string? Evidence { get; init; }
}

public sealed record InsightGoal(string Id, string Title, string State,
    IReadOnlyList<InsightMilestone> Steps, IReadOnlyList<string> Matches)
{
    public DateTimeOffset? TargetAt { get; init; }
}

public sealed record InsightMilestone(string Label, bool Done, string Detail)
{
    public int? Minutes { get; init; }
}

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

    public bool? SpokenBriefings { get; init; }

    public string? BriefingLength { get; init; }

    /// <summary>Optional account-wide IANA zone or UTC. Also affects quiet hours and briefings.</summary>
    public string? TimeZone { get; init; }

    /// <summary>Supply the whole weekly schedule or omit it to preserve existing hours.</summary>
    public IReadOnlyList<InsightWorkday>? WorkSchedule { get; init; }
}

/// <summary>Omit the ID when creating a goal. Only the server supplies verification details and matches.</summary>
public sealed record InsightGoalUpdate(string Title, string State, IReadOnlyList<InsightMilestoneUpdate> Steps, string? Id = null)
{
    [JsonIgnore]
    public bool HasTargetAt { get; private init; }

    /// <summary>Omit to preserve the target. Set to null to remove an explicit target.</summary>
    public DateTimeOffset? TargetAt
    {
        get;
        init
        {
            field = value;
            HasTargetAt = true;
        }
    }
}

public sealed record InsightMilestoneUpdate(string Label, bool Done)
{
    [JsonIgnore]
    public bool HasMinutes { get; private init; }

    /// <summary>Optional estimate from 1 to 4800 minutes. Explicit null clears the estimate.</summary>
    public int? Minutes
    {
        get;
        init
        {
            field = value;
            HasMinutes = true;
        }
    }
}
