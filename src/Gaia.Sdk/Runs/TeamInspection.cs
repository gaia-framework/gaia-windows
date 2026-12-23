namespace Gaia.Sdk.Runs;

/// <summary>Counts for a team turn. Usage is already included in the turn's totals.</summary>
public record TeamTurnSummary(string Status, int Tasks, int Accepted, int Attempts);

/// <summary>Owner-only plan metadata. Resolve worker usage through the execution tree, once per child run.</summary>
public sealed record TeamInspection(
    string Status,
    int Tasks,
    int Accepted,
    int Attempts,
    bool Partial,
    IReadOnlyList<TeamInspectionAssignment> Assignments,
    IReadOnlyList<TeamInspectionMessage> Messages,
    IReadOnlyList<TeamInspectionAllowance> Allowances,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? FinishedAt = null,
    int? PeakConcurrentAttempts = null) : TeamTurnSummary(Status, Tasks, Accepted, Attempts);

/// <summary>Configured reservation limits. Cost reserved against a limit is separate from settled cost.</summary>
public sealed record TeamInspectionAllowance(string Resource, long Limit, long Used, long Remaining);

public sealed record TeamInspectionAssignment(
    string Key,
    string Role,
    string State,
    IReadOnlyList<string> DependsOn,
    IReadOnlyList<TeamInspectionAttempt> Attempts,
    long? DependencyWaitMs = null,
    IReadOnlyList<TeamInspectionReview>? Reviews = null);

/// <summary>One decision in board order. A task may be reviewed before assignment or repeatedly on the same attempt.</summary>
public sealed record TeamInspectionReview(string Decision, DateTimeOffset DecidedAt, string Actor, int? Attempt = null);

/// <summary>
/// Worker is a positive ordinal within one team. Role is the role at admission, before any subsequent task edits.
/// RevisionRequested identifies work performed in response to a previous revision request.
/// </summary>
public sealed record TeamInspectionAttempt(
    int Attempt,
    string ChildRunId,
    string Status,
    bool RevisionRequested,
    DateTimeOffset? AdmittedAt = null,
    DateTimeOffset? CompletedAt = null,
    string? Decision = null,
    DateTimeOffset? DecidedAt = null,
    long? ReviewWaitMs = null,
    long? ApprovalWaitMs = null,
    bool? PendingApproval = null,
    int? Worker = null,
    string? Role = null);

/// <summary>Retrieval records an inbox read. No message text is exposed.</summary>
public sealed record TeamInspectionMessage(
    string SenderRunId,
    string RecipientRunId,
    DateTimeOffset QueuedAt,
    string Status,
    DateTimeOffset? RetrievedAt = null);
