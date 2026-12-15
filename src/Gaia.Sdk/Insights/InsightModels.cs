using System.Text.Json.Serialization;

namespace Gaia.Sdk.Insights;

public sealed record InsightStatus(
    bool Available,
    bool Shadow,
    bool Running,
    double? OldestDueSeconds,
    bool ModelEnabled,
    bool ActionsEnabled,
    DateTimeOffset ServerTime)
{
    // Older servers enforce delivery at dispatch without publishing channel switches.
    public bool? NotificationsEnabled { get; init; }

    public bool? VoiceEnabled { get; init; }

    public bool? ReviewEnabled { get; init; }

    public int? ModelRequestCeiling { get; init; }

    public bool? ServerShadow { get; init; }

    public int? NotificationCeiling { get; init; }

    public bool? TimedReminders { get; init; }

    public bool? ContinuityEnabled { get; init; }

    public bool? ReliabilityEnabled { get; init; }

    public bool? AutomaticRemindersEnabled { get; init; }
}

public sealed record InsightPreferences
{
    public int Revision { get; init; }

    public bool Enabled { get; init; }

    public bool Paused { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Shadow { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RespectAvailability { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ReflectOnFeedback { get; init; }

    /// <summary>False if the server omitted this field. An explicit null clears the alert pause.</summary>
    [JsonIgnore]
    public bool HasFocusUntil { get; private init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? FocusUntil
    {
        get => field;
        init
        {
            field = value;
            HasFocusUntil = true;
        }
    }

    public string Level { get; init; } = "balanced";

    public string[] Categories { get; init; } = [];

    public string[] Sources { get; init; } = [];

    public string TimeZone { get; init; } = "UTC";

    /// <summary>Omit timeZone from the preferences patch, leaving its saved value intact.</summary>
    [JsonIgnore]
    public bool PreserveTimeZone { get; init; }

    public string QuietStart { get; init; } = "22:00";

    public string QuietEnd { get; init; } = "08:00";

    public int DailyLimit { get; init; } = 3;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DailyModelLimit { get; init; }

    // An explicit null turns a previously scheduled briefing off.
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? BriefingTime { get; init; }

    public bool Voice { get; init; }

    // Older servers omit support for inline date questions. Preserve an explicit opt-out.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ClarifyDates { get; init; }

    public bool Personalize { get; init; }

    public bool Model { get; init; }

    public bool Investigate { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Semantic { get; init; }

    public bool Toast { get; init; }

    public bool Push { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InsightReliability? Reliability { get; init; }
}

public sealed record InsightSource(string Id, string Label, string Kind, string Description);

public sealed record InsightEvidence(
    string Label,
    string Excerpt,
    DateTimeOffset ObservedAt,
    string Source,
    string? ConversationId = null,
    string? MessageId = null,
    string? Url = null);

public sealed record Insight
{
    public required string Id { get; init; }

    public int Revision { get; init; }

    public required string Kind { get; init; }

    public required string Title { get; init; }

    public required string Summary { get; init; }

    public required string Why { get; init; }

    public required string Classification { get; init; }

    public required string State { get; init; }

    public bool Urgent { get; init; }

    public string? Priority { get; init; }

    public string? PlanningNote { get; init; }

    public InsightDelivery? Delivery { get; init; }

    public bool Read { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset VerifiedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? SnoozedUntil { get; init; }

    public DateTimeOffset? ConfirmedDueAt { get; init; }

    public string? Investigation { get; init; }

    public string? ProjectId { get; init; }

    public string? AssistantId { get; init; }

    public IReadOnlyList<InsightEvidence> Evidence { get; init; } = [];

    public IReadOnlyList<string> Actions { get; init; } = [];

    public IReadOnlyList<InsightActivity> Activity { get; init; } = [];

    public IReadOnlyList<InsightRevision> Revisions { get; init; } = [];
}

public sealed record InsightRevision(int Revision, DateTimeOffset At, string Reason);

public sealed record InsightScope(string? ProjectId = null, string? AssistantId = null);

public sealed record InsightPage(IReadOnlyList<Insight> Items, string? NextCursor);

public sealed record InsightCatchUp(
    IReadOnlyList<Insight> Items,
    DateTimeOffset? LastVisitAt,
    DateTimeOffset AsOf,
    string? Checkpoint,
    int Remaining);

/// <summary>Temporary delivery choices for a simulation. Omitted values use the saved preference.</summary>
public sealed record InsightQuietPreview(
    string? QuietStart = null,
    string? QuietEnd = null,
    int? DailyLimit = null,
    string? Level = null,
    bool? Toast = null,
    bool? Push = null,
    bool? Voice = null);

public sealed record InsightQuietReason(string Code, string Label, int Count);

public sealed record InsightQuietComparison(IReadOnlyList<InsightQuietReason> Reasons, int Eligible);

public sealed record InsightQuietReport(
    DateTimeOffset AsOf,
    IReadOnlyList<InsightQuietReason> Reasons,
    int Eligible,
    InsightQuietComparison? Preview);

public sealed record InsightSourceCheck(string Source, string Status, DateTimeOffset? CheckedAt, DateTimeOffset? RetryAt);

public sealed record InsightDiagnostics(
    DateTimeOffset? LastSweepAt,
    int Pending,
    bool StaleLease,
    int ModelRequests,
    int Interruptions,
    IReadOnlyList<InsightSourceCheck> Sources);

public sealed record EarlierCommitment(string Id, string Title, string Summary, string Source, DateTimeOffset ObservedAt);

public sealed record InsightHistoryPreview(string PreviewId, DateTimeOffset ExpiresAt, IReadOnlyList<EarlierCommitment> Items);

public sealed record InsightPreview(
    string Id,
    string Title,
    string Description,
    DateTimeOffset ExpiresAt,
    bool RequiresApproval);

public sealed record InsightActivity(
    string Action,
    string Status,
    DateTimeOffset At,
    string? ConversationId = null,
    string? RunId = null);

public sealed record InsightReceipt(string Status, string Summary, string? ConversationId = null, string? RunId = null);
