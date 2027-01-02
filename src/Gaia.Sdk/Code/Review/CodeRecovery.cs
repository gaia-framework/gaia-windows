using System.Text.Json;

namespace Gaia.Sdk.Code;

/// <summary>One failed attempt. Identical revisions can have different failure IDs.</summary>
public sealed record CodeFailure(string Id, string Phase, string Outcome, bool RetryCheck, string? Revision = null);

public static class CodeRecovery
{
    private const string ReviewState = "review";
    private const string FailureReason = "failure";
    private const string Failed = "failed";
    private const string VerificationPhase = "verification";

    /// <summary>Raw status remains available even when a personal alert is cleared or archived.</summary>
    public static string Attention(this CodeSession task) => task switch
    {
        { State: "stopping" or "stopped" or "cancelled" } => "none",
        { State: "running", Approval: not null } => "approval",
        { State: "running" or ReviewState, Question: { } q } when
            !string.IsNullOrWhiteSpace(q.Id) && !string.IsNullOrWhiteSpace(q.Text) => "question",
        { State: "blocked" } => "blocked",
        { AttentionReason: "approval" or "question" or "blocked" or FailureReason or "none" } => task.AttentionReason,
        { Failure.Outcome: "unconfigured" } => "none",
        { State: Failed } => FailureReason,
        { State: ReviewState } when task.Review?.Checks?.Any(check => check?.Status == Failed) == true => FailureReason,
        _ => "none"
    };

    public static bool Archived(this CodeSession task, CodeAssignment? assignment) =>
        !task.InProgress && task.Version > 0 && assignment?.SessionId == task.Id && assignment.ArchivedVersion == task.Version;

    public static bool Acknowledged(this CodeSession task, CodeAssignment? assignment) =>
        assignment?.SessionId == task.Id && !string.IsNullOrWhiteSpace(task.Failure?.Id) &&
        task.Failure.Id == assignment.AcknowledgedFailureId;

    public static bool NeedsAttention(this CodeSession task, CodeAssignment? assignment) =>
        task.Attention() switch
        {
            "none" => false,
            FailureReason => !task.Acknowledged(assignment),
            _ => true
        };

    public static bool CanAcknowledge(this CodeCapabilities? access, CodeSession? task) =>
        access is { Available: true, CanReview: true, Projects: true, FailureRecovery: true } &&
        task is { State: Failed or ReviewState, Version: > 0 } && task.Attention() == FailureReason &&
        !string.IsNullOrWhiteSpace(task.Failure?.Id);

    internal static bool HasRetryEvidence(this CodeSession? task) =>
        task is { State: Failed, Version: > 0, ChatOnly: false, AccessMode: not "read", CheckConfigured: not false,
            Failure: { Phase: VerificationPhase, Outcome: "incomplete", RetryCheck: true } failure, Review: { } review } &&
        task.Attention() == FailureReason && !string.IsNullOrWhiteSpace(failure.Id) &&
        !string.IsNullOrWhiteSpace(failure.Revision) && failure.Revision == review.Revision;

    public static bool CanRetryCheck(this CodeCapabilities? access, CodeSession? task) =>
        access is { Available: true, CanReview: true, FailureRecovery: true } && task.HasRetryEvidence() &&
        access.Actions?.Contains("rerun", StringComparer.Ordinal) == true &&
        access.Targets?.Any(target => target.Id == task!.TargetId) == true;

    public static string FailureSummary(this CodeSession task)
    {
        if (task.State is not (Failed or ReviewState)) return "";
        if (task.CheckConfigured == false || task.Failure?.Outcome == "unconfigured")
            return task.State == Failed && task.Failure?.Phase is "execution" or "setup"
                ? "Task failed. No check configured." : "No check configured.";
        if (task.Failure == null && task.Attention() != FailureReason) return "";

        var saved = task.Review is { Files.Length: > 0 } && !string.IsNullOrWhiteSpace(task.Review.Diff);
        var prefix = saved ? "Changes saved. " : "";
        return task.Failure switch
        {
            { Phase: "setup" } => "Setup failed. Check the repository access and reconnect the host.",
            { Phase: "execution" } => prefix + "Task execution failed. Review activity before continuing.",
            { Phase: VerificationPhase, Outcome: "unknown" } =>
                prefix + "The check outcome is unknown. Confirm what ran on the host before taking further action.",
            { Phase: VerificationPhase, Outcome: "incomplete" } => prefix + "Verification didn’t complete.",
            { Phase: VerificationPhase, Outcome: Failed } => prefix + "A check failed. Review the check output.",
            _ when task.Review?.Checks?.Any(c => c?.Status == Failed) == true =>
                prefix + "A check failed. Review the check output.",
            _ => prefix + "The task failed. Review the activity before continuing."
        };
    }
}

public sealed partial class CodeSessionsClient
{
    /// <summary>Change only the alert for this failure occurrence. Session history and archive state are unaffected.</summary>
    public async Task<CodeProjects> AcknowledgeFailureAsync(CodeCapabilities access, CodeProjects organization,
        CodeSession session, bool acknowledged, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentOutOfRangeException.ThrowIfNegative(organization.Version);
        if (!access.CanAcknowledge(session) || !ValidId(session.Id))
            throw new ArgumentException("Refresh and choose a current failure.", nameof(session));

        var request = new { action = "acknowledgeFailure", organization.Version, sessionId = session.Id,
            failureId = session.Failure!.Id, acknowledged };
        var updated = CodeProjects.Validate(await SendScopedAsync<CodeProjects>(HttpMethod.Post, ProjectsRoute, request, token));
        var assignment = updated.Items.SingleOrDefault(item => item.SessionId == session.Id);
        if (updated.Version < organization.Version || session.Acknowledged(assignment) != acknowledged)
            throw new JsonException("The server did not confirm the acknowledgment.");
        return updated;
    }

    public async Task<CodeProjects> ArchiveSessionAsync(long version, CodeSession session, bool archived,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(session.Version);
        if (session.InProgress) throw new InvalidOperationException("Wait for the active task to finish before archiving.");
        var request = new { version, action = "archive", sessionId = session.Id, sessionVersion = session.Version, archived };
        var updated = await SendScopedAsync<CodeProjects>(HttpMethod.Post, ProjectsRoute, request, token);
        return CodeProjects.Validate(updated);
    }

    /// <summary>Retry only a configured check with retained verification evidence. Never send a task instruction.</summary>
    public Task<CodeSession> RetryCheckAsync(Guid requestId, CodeCapabilities access, CodeSession session,
        CancellationToken token = default)
    {
        if (requestId == Guid.Empty || !access.CanRetryCheck(session))
            throw new ArgumentException("Refresh and check the current revision before retrying.", nameof(session));
        return ReadSessionAsync(HttpMethod.Post, Path(session.Id) + "/actions",
            new { requestId, session.Version, action = "rerun", session.Failure!.Revision, failureId = session.Failure.Id },
            session.Id, token);
    }
}
