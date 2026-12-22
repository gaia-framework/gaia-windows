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
    bool FeedbackEnabled = false);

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

public sealed record RunExperienceConfig(double SampleRate = 0, bool InspectionEnabled = false);

public sealed record RunExperienceSample(string Stage, int DurationMs);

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
    int? Compactions = null);

public sealed record RunEvaluationTool(string Tool, string Status);
