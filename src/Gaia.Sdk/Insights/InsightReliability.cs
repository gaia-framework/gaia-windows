namespace Gaia.Sdk.Insights;

/// <summary>Complete set of priority, delivery and planning choices on supporting servers.</summary>
public sealed record InsightReliability
{
    public string[] Priorities { get; init; } = [];

    public int Reserve { get; init; }

    public bool BypassCooldown { get; init; }

    public bool AllowBusy { get; init; }

    public bool CriticalQuiet { get; init; }

    public string[] CriticalCategories { get; init; } = [];

    public string[] CriticalSources { get; init; } = [];

    public string[] AlertProjects { get; init; } = [];

    public bool AutoReminders { get; init; }

    public int LeadMinutes { get; init; } = 15;

    public int RetryMinutes { get; init; }

    public int RetryLimit { get; init; }

    public bool Planning { get; init; }

    public bool? PredictiveAlerts { get; init; }

    public int EffortMinutes { get; init; } = 30;

    public int TravelMinutes { get; init; }

    public bool DiscoverDependencies { get; init; }

    public bool LearnOutcomes { get; init; }

    public bool? LearnBehavior { get; init; }
}

public sealed record InsightDelivery(string Stage, int Attempts, bool Acknowledged, bool Protected,
    bool CanProtect, IReadOnlyList<InsightDeliveryEvent> Events, string? Outcome = null, string? NotificationId = null);

public sealed record InsightDeliveryEvent(string Stage, DateTimeOffset At, string Detail);

/// <summary>Observations from feedback in one destination, including a comparison with the preceding window.</summary>
public sealed record InsightEvaluation(
    int Days,
    int Helpful,
    int Inaccurate,
    int Mistimed,
    int Missed,
    int Dismissed,
    int PreviousHelpful,
    int PreviousRated,
    int Rated,
    string Summary,
    string Advice);
