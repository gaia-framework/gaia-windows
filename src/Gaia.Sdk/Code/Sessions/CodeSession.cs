using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

public sealed record CodeDebugEvidence(string Label, string Revision, string Jpeg);

public sealed record CodeClarification(string Question, string? Answer = null);

/// <summary>A display-safe update supplied by the server for a single turn.</summary>
public sealed record CodeRunEntry(string Kind, string Text, DateTimeOffset At)
{
    public string? Id { get; init; }
    public string? Operation { get; init; }
    public string? State { get; init; }
    public string? Path { get; init; }
    public string? Command { get; init; }
    public long? Additions { get; init; }
    public long? Deletions { get; init; }
    public bool? HasDetail { get; init; }
}

/// <summary>Last model request only. Usable tokens exclude the reserved output allowance.</summary>
public sealed record CodeRunContext(long InputTokens, long WindowTokens, long ReservedOutputTokens,
    long UsableTokens, string Accuracy, DateTimeOffset At);

/// <summary>Read-only captured activity, separate from the workspace's review and current files.</summary>
public sealed record CodeRunDetail(bool Truncated, string? Patch = null, string? Output = null);

/// <summary>Server timings, public updates and optional observed usage for a single run.</summary>
public sealed record CodeRunActivity(string Id, DateTimeOffset StartedAt, string Status, CodeRunEntry[] Entries,
    DateTimeOffset? FinishedAt = null, long? Omitted = null, long? InputTokens = null, long? OutputTokens = null)
{
    public CodeRunContext? Context { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeRunAgent[]? Agents { get; init; }
}

/// <summary>A specialist's public assignment, progress and independent context for the owning run.</summary>
public sealed record CodeRunAgent(string Id, string Name, string Task, string Model, string Status,
    DateTimeOffset UpdatedAt, string? Summary = null, string? Team = null, CodeRunContext? Context = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Workspace { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeAgentChange[]? Changes { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Integration { get; init; }
}

public sealed record CodeTurn(string Prompt, string Summary, string? Model = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeAttachment[]? Attachments { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeSteeringNote[]? Steering { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningEffort { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeClarification[]? Clarifications { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeRunActivity? Activity { get; init; }
}

public sealed record CodePendingQuestion(string Id, string Text, string[] Options)
{
    /// <summary>All prompts in a single request. When present, send their answers together.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeQuestionItem[]? Items { get; init; }
}

/// <summary>Draft and Skipped reflect the latest choice supplied during a voice call, if any.</summary>
public sealed record CodeQuestionItem(string Id, string Text, string[] Options, string? Draft = null, bool Skipped = false);

/// <summary>Provide either a nonempty answer or an explicit skip for the identified item.</summary>
public sealed record CodeQuestionReply(string Id, string? Answer = null, bool Skip = false);

public sealed record CodeCompaction(string State, DateTimeOffset At);

public sealed record CodeRoutineReference(string Id, string Name, string Kind, string Revision);

public sealed record CodeSessionList(CodeSession[] Sessions, string? Next = null);

/// <summary>Read-only status for one independently authorized task started by this session.</summary>
public sealed record CodeRelatedTask(string Id, string TargetId, string Repository, string Host, string Branch,
    long Version, string State, bool NeedsInput, string? Revision = null, int? ChangedFiles = null,
    string[]? Checks = null, bool? Truncated = null, string? PullRequest = null,
    bool? PullRequestReady = null, string? MergedSha = null)
{
    [JsonIgnore]
    public string StateLabel => CodeSession.FormatState(State);
}

public sealed record CodeSession(string Id, string Title, string Repository, string Branch, string Host,
    string Model, string State, long Version, DateTimeOffset UpdatedAt, string? Message = null, CodeReview? Review = null,
    string? TargetId = null, string? Destination = null, CodeComment[]? Comments = null, string? CommitSha = null,
    CodeTurn[]? History = null, string? Attempt = null, string? QueuedPrompt = null, string? QueuedModel = null,
    string? CommitRevision = null, string? Pushed = null, bool? Github = null, string? PullRequest = null,
    string? InterruptedBase = null)
{
    private const string RunningState = "running";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AttentionReason { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeFailure? Failure { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CheckConfigured { get; init; }

    [JsonPropertyName("canContinue")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ContinuationAllowed { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Origin { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DraftId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChatOnly { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SuggestedTargetId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessMode { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BaseBranch { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentTaskId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeRelatedTask[]? RelatedTasks { get; init; }

    /// <summary>Allowed GitHub operations for the current authorization and review.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? GithubActions { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PullRequestReady { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MergedSha { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeAttachment[]? QueuedAttachments { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeBrowserActivity? BrowserActivity { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Delegation { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AgentEdits { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AgentWorkspace { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Steerable { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeSteeringNote[]? Steering { get; init; }

    /// <summary>Zero-based position of the first included turn. Absent on older servers.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? HistoryStart { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? HistoryTotal { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningEffort { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? QueuedReasoningEffort { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeDebugEvidence[]? DebugEvidence { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodePendingQuestion? Question { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeToolApproval? Approval { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodePermissions? Permissions { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeCompaction? Compaction { get; init; }

    /// <summary>Identifies an automated run that must not receive a manual handoff.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeRoutineReference? Routine { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Checkpoints { get; init; }

    /// <summary>Return the distinct review and checkpoint revisions eligible for comparison.</summary>
    public string[] GetSavedRevisions() => new[] { Review?.Base }.Concat(Checkpoints ?? [])
        .Append(CommitSha).Append(Review?.Revision).OfType<string>()
        .Where(r => !string.IsNullOrWhiteSpace(r) && r.Length <= 64 && !r.Any(char.IsControl))
        .Distinct(StringComparer.Ordinal).ToArray();

    internal static string FormatState(string state) => state switch
    {
        "review" => "Ready for review",
        RunningState => "Running",
        "queued" => "Queued",
        "stopped" => "Stopped",
        "stopping" => "Stopping",
        "failed" => "Failed",
        "blocked" => "Blocked",
        _ => "Unknown status"
    };

    [JsonIgnore]
    public string StateLabel => FormatState(State);

    public string? RecoveryRevision(string action)
    {
        if (State != "blocked" || Version <= 0) return null;
        var value = action switch
        {
            "snapshot" when Review == null => InterruptedBase,
            "recover" => Review?.Revision,
            _ => null
        };
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    [JsonIgnore]
    public bool InProgress => State is "queued" or RunningState or "stopping";

    [JsonIgnore]
    public bool CanStop => State is "queued" or RunningState;

    [JsonIgnore]
    public bool CanContinue => ContinuationAllowed != false && State is "review" or "failed" or "stopped";

    [JsonIgnore]
    public bool CanQueue => State == RunningState && !string.IsNullOrWhiteSpace(Attempt) && QueuedPrompt == null;

    [JsonIgnore]
    public bool ReadyToPublish => Review is { Truncated: false, Checks.Length: > 0 }
        && Review.Checks.All(item => item?.Status == "passed");

    [JsonIgnore]
    public bool HasPushTarget => !string.IsNullOrWhiteSpace(Destination) && !string.IsNullOrWhiteSpace(CommitSha)
        && !string.IsNullOrWhiteSpace(CommitRevision) && CommitRevision == Review?.Revision;

    /// <summary>Use only for an explicit follow-up from a review showing the published GitHub head.</summary>
    [JsonIgnore]
    public string? FollowUpGithubHead => State == "review" && Github == true &&
        !string.IsNullOrWhiteSpace(CommitSha) && Pushed == CommitSha ? Pushed : null;

    [JsonIgnore]
    public bool CanDraft => Github == true && HasPushTarget && Pushed == CommitSha && PullRequest == null;

    private bool CanUseGithub(string action, bool paired) =>
        Github is true && (GithubActions?.Contains(action, StringComparer.Ordinal) ??
            (!paired && action is "push" or "draft"));

    private bool HasPublishedPullRequest =>
        HasPushTarget && Pushed == CommitSha && !string.IsNullOrWhiteSpace(PullRequest);

    internal bool CanPublish(string action, bool paired) =>
        AccessMode != "read" && MergedSha == null && ReadyToPublish && !string.IsNullOrWhiteSpace(Review?.Revision) && (action switch
        {
            // Files are relative to the branch base. An empty diff after a commit can be
            // a valid revert, but a fresh, unchanged checkout has nothing to commit.
            "commit" => CommitRevision != Review.Revision &&
                (!string.IsNullOrWhiteSpace(CommitSha) || Review.Files is not { Length: 0 }),
            "push" => HasPushTarget && Pushed != CommitSha && (Github != true || CanUseGithub(action, paired)),
            "draft" => CanDraft && CanUseGithub(action, paired),
            "ready" => HasPublishedPullRequest && PullRequestReady is not true && CanUseGithub(action, paired),
            "merge" => HasPublishedPullRequest && PullRequestReady is true && CanUseGithub(action, paired),
            _ => false
        });

    [JsonIgnore]
    public string PublicationSummary
    {
        get
        {
            var count = Review?.Checks?.Count(check => check?.Status == "passed") ?? 0;
            var checks = count == 1 ? "1 check passed" : $"{count} checks passed";
            var summary = $"{Repository} · {Host}\nBranch  {Branch}\nReview  {Review?.Revision}\n{checks}";
            var changes = (Review?.Files ?? []).OfType<CodeChange>().Select(item => $"{item.Status}  {item.Path}");
            var files = string.Join("\n", changes);
            return files.Length == 0 ? summary : $"{summary}\n\n{files}";
        }
    }
}

public sealed record CodeReview(string Revision, string? Diff, bool Truncated, CodeCheck[]? Checks,
    CodeChange[]? Files = null, string? Base = null);

public sealed record CodeChange(string Path, string Status, string? Previous = null);

public sealed record CodeComment(string Body, string Revision, string? Path = null, int? Line = null);

public sealed record CodePairing(string Code, DateTimeOffset ExpiresAt);

public sealed record CodeCheck(string Name, string Status, string? Output);
