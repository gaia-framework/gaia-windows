namespace Gaia.Sdk.Runs;

/// <summary>Owner-scoped snapshot. Usage describes this Run alone, unless explicitly read from the tree.</summary>
public sealed record RunInspection(
    string RunId,
    string Status,
    DateTimeOffset CreatedAt,
    RunInspectionContext Context,
    RunInspectionUsage Usage,
    IReadOnlyList<RunInspectionEvent> Timeline,
    IReadOnlyList<string> Gaps,
    DateTimeOffset? CompletedAt = null,
    string? Model = null,
    string? StatusDetail = null,
    string? Origin = null,
    string? AdmissionTraceId = null,
    RunDiagnostics? Diagnostics = null,
    RunExecutionTree? Tree = null,
    RunFeedback? Feedback = null,
    bool FeedbackEnabled = false)
{
    public RunInspectionVersions? Versions { get; init; }

    public TeamInspection? Team { get; init; }
}

/// <summary>Opaque revision labels recorded when the run started. Older runs may have no labels.</summary>
public sealed record RunInspectionVersions(
    string? Instructions = null,
    string? Tools = null,
    string? Settings = null,
    string? Agent = null,
    string? Release = null);

/// <summary>Totals cover the returned turns only. Child usage is already included in usage.</summary>
public sealed record ConversationInspection(
    string ConversationId,
    IReadOnlyList<ConversationInspectionTurn> Turns,
    RunInspectionUsage Usage,
    RunInspectionUsage ChildUsage,
    IReadOnlyList<ConversationModelUsage> Models,
    int ToolCalls,
    int ChildRuns,
    int ModelSwitches,
    bool Partial,
    string? NextBefore = null);

public sealed record ConversationInspectionTurn(
    string RunId,
    string Status,
    DateTimeOffset CreatedAt,
    int ToolCalls,
    int ChildRuns,
    RunInspectionUsage Usage,
    DateTimeOffset? CompletedAt = null,
    string? Model = null,
    int? HistoryMessages = null,
    long? InputContextTokens = null,
    RunInspectionVersions? Versions = null)
{
    public TeamTurnSummary? Team { get; init; }
}

public sealed record ConversationModelUsage(RunInspectionUsage Usage, string? Model = null);

public sealed record RunInspectionContext(
    int? HistoryMessages = null,
    int? AvailableTools = null,
    string? Scope = null,
    int? MemoryClaims = null,
    int? Compactions = null,
    int? ContextCountingSkips = null);

/// <summary>Absent counts are unknown. Cache reads and reasoning are subsets. Never add budget holds to cost.</summary>
public sealed record RunInspectionUsage(
    int? Reservations = null,
    int? MissingTokenReports = null,
    int? Unpriced = null,
    long? InputTokens = null,
    long? OutputTokens = null,
    long? CachedInputTokens = null,
    long? ReasoningOutputTokens = null,
    long? ReportedCostMicroUnits = null,
    long? EstimatedCostMicroUnits = null);

public sealed record RunInspectionEvent(
    string Kind,
    DateTimeOffset At,
    string? Status = null,
    string? State = null,
    string? Name = null,
    string? RunId = null,
    DateTimeOffset? DecidedAt = null,
    DateTimeOffset? CompletedAt = null,
    RunInspectionUsage? Usage = null,
    long? ReservedCostMicroUnits = null);

public sealed record RunDiagnostics(
    IReadOnlyList<RunOperation> Operations,
    bool Truncated,
    IReadOnlyList<string> Warnings,
    IReadOnlyDictionary<string, double>? Context = null);

public sealed record RunOperation(
    string Kind,
    DateTimeOffset At,
    string Status,
    double? DurationMs = null,
    string? Name = null,
    string? Provider = null,
    string? Model = null,
    string? Reason = null,
    long? InputTokens = null,
    long? OutputTokens = null,
    int? HttpStatus = null,
    long? WaitMs = null,
    int? Retries = null);

public sealed record RunExecutionTree(
    IReadOnlyList<RunInspectionNode> Nodes,
    RunInspectionUsage Usage,
    bool Partial);

public sealed record RunInspectionNode(
    string RunId,
    string Status,
    DateTimeOffset CreatedAt,
    RunInspectionUsage Usage,
    string? ParentRunId = null,
    string? Model = null,
    DateTimeOffset? CompletedAt = null);

public sealed record RunFeedback(string Rating, string? Reason = null);

public sealed record RunExperienceConfig(double SampleRate = 0, bool InspectionEnabled = false)
{
    public bool ConversationInspectionEnabled { get; init; }

    public bool CoverageEnabled { get; init; }
}

public sealed record RunExperienceSample(string Stage, int DurationMs);

public sealed record RunExperienceCoverage(string Stage, string Outcome, int Count);

/// <summary>Only the fields in the reviewed, sanitized evaluation contract can be exported.</summary>
public sealed record RunEvaluationSample(
    int Version,
    string Status,
    bool Partial,
    IReadOnlyList<RunEvaluationTool> Tools,
    IReadOnlyList<string> Approvals,
    IReadOnlyList<string> Children,
    long? DurationMs = null,
    long? InputTokens = null,
    long? OutputTokens = null,
    long? ReportedCostMicroUnits = null,
    int? Compactions = null)
{
    public RunEvaluationTeam? Team { get; init; }
}

public sealed record RunEvaluationTeam(
    string Status,
    int Tasks,
    int Accepted,
    int Abandoned,
    int Attempts,
    int Retries,
    int Dependencies,
    int Messages,
    int Delivered,
    RunEvaluationTreeUsage Tree);

public sealed record RunEvaluationTreeUsage(
    bool Partial,
    long? InputTokens = null,
    long? OutputTokens = null,
    long? ReportedCostMicroUnits = null);

public sealed record RunEvaluationTool(string Tool, string Status);
