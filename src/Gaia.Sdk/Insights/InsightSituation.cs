namespace Gaia.Sdk.Insights;

/// <summary>A scoped goal and its current, authorized supporting records.</summary>
public sealed record InsightSituation(
    string Id,
    string Title,
    string Summary,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<InsightSituationLink> Links,
    IReadOnlyList<InsightSituationEvent> History)
{
    public string? Plan { get; init; }

    public string? Investigation { get; init; }

    public InsightOutlook? Outlook { get; init; }
}

/// <summary>Scoped evidence and a projection based on the currently authorized information.</summary>
public sealed record InsightOutlook(
    string Status,
    string Summary,
    DateTimeOffset? TargetAt,
    DateTimeOffset? StartBy,
    IReadOnlyList<InsightPlannedMilestone> Milestones,
    IReadOnlyList<string> Facts,
    IReadOnlyList<string> Risks,
    string Next,
    IReadOnlyList<string> EvidenceIds);

public sealed record InsightPlannedMilestone(string Label, int Minutes, DateTimeOffset? StartAt, DateTimeOffset? FinishAt);

/// <summary>Only verified and owner-confirmed records are established connections.</summary>
public sealed record InsightSituationLink(string ItemId, string Title, string Reason, string Relationship)
{
    public string? Relation { get; init; }

    public int? ItemRevision { get; init; }

    public bool NeedsReview { get; init; }
}

public sealed record InsightSituationEvent(DateTimeOffset At, string Detail);
