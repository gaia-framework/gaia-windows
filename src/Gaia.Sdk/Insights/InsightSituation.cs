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
}

/// <summary>Only verified and owner-confirmed records are established connections.</summary>
public sealed record InsightSituationLink(string ItemId, string Title, string Reason, string Relationship);

public sealed record InsightSituationEvent(DateTimeOffset At, string Detail);
