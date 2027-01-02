using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

public sealed record CodeCapabilities(bool Enabled, int Version, bool CanCreate, bool CanReview, CodeTarget[]? Targets,
    string[]? Actions = null, bool Interactive = false, bool CanPair = false,
    bool Projects = false, bool ReviewScopes = false, bool SideChat = false,
    string? Model = null, string[]? Models = null, bool Archive = false,
    bool TurnModels = false, bool WorktreeStatus = false, bool Routines = false, bool Ci = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FailureRecovery { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChatDelegation { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChatTasks { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChatTaskPolicy { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RepositoryOptional { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ManagedRepositories { get; init; }

    [JsonIgnore]
    public bool CanManageRepositories => Available && CanCreate && ManagedRepositories;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WebOrigin { get; init; }

    [JsonIgnore]
    public bool CanStartSession => Available && CanCreate && (RepositoryOptional || Targets?.Length > 0);

    public bool CanAttachRepository(CodeSession? session) => CanStartSession && RepositoryOptional &&
        Targets?.Length > 0 && session is { ChatOnly: true, CanContinue: true };

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? DelegationModes { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AgentEdits { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LocalAgentEdits { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SharedAgentEdits { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BrowserSessions { get; init; }

    public bool OffersBrowser(CodeSession? session) =>
        Available && BrowserSessions && session is { Routine: null, TargetId: { Length: > 0 } id } &&
        Targets?.Any(target => target.Id == id && target.Interactive) == true;

    public bool SupportsDelegation(string? mode) => Available && CanCreate && mode is "standard" or "team"
        && DelegationModes?.Contains(mode, StringComparer.Ordinal) == true;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string[]>? MediaInputs { get; init; }

    /// <summary>Only the media types explicitly enabled for this exact coding model.</summary>
    public string[] MediaFor(string? model)
    {
        if (!Available || !CanCreate || string.IsNullOrWhiteSpace(model) ||
            model != Model && !GetModelChoices().Contains(model, StringComparer.Ordinal) ||
            MediaInputs?.TryGetValue(model, out var choices) != true || choices == null)
            return [];

        return choices.Where(kind => kind is "image" or "audio" or "video").Distinct(StringComparer.Ordinal).ToArray();
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DraftScope { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string[]>? ReasoningEfforts { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ToolApprovals { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SessionPermissions { get; init; }

    /// <summary>Efforts advertised for the exact approved model, in server order.</summary>
    public string[] EffortsFor(string? model)
    {
        if (!Available || !CanCreate || string.IsNullOrWhiteSpace(model) ||
            model != Model && !GetModelChoices().Contains(model, StringComparer.Ordinal) ||
            ReasoningEfforts?.TryGetValue(model, out var choices) != true || choices == null)
            return [];

        return choices.Where(CodeReasoning.IsLevel).Distinct(StringComparer.Ordinal).ToArray();
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LinkedChecks { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CheckBatches { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Questions { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GroupedQuestions { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Steering { get; init; }

    /// <summary>Steering changes only a running attempt. The follow-up queue is independent.</summary>
    public bool CanSteer(CodeSession? session)
        => Available && CanCreate && Steering && session is
            { State: "running", Steerable: true, Approval: null, Routine: null, Version: > 0 } &&
            !string.IsNullOrWhiteSpace(session.Attempt);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RenameSessions { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CustomBranches { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Workflows { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Ranges { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MergePreview { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Rebase { get; init; }

    public bool CanRebase(CodeSession? session)
        => Rebase && CanReview && CanUseTerminal(session) &&
            session is { Version: > 0, Pushed: null, PullRequest: null, Review: { Revision.Length: > 0 } review } &&
            IsTaskBranch(session) && !string.IsNullOrWhiteSpace(session.CommitSha) &&
            session.CommitRevision == review.Revision;

    private bool IsTaskBranch(CodeSession session)
        => session.Branch == $"gaia/{session.Id}" ||
            CustomBranches && !string.IsNullOrWhiteSpace(session.Branch) &&
            Targets?.Any(target => target.Id == session.TargetId && target.Branch != session.Branch) == true;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CodeExtension[]? Extensions { get; init; }

    public CodeExtension[] AvailableExtensions(CodeSession? session)
        => !CanReview || !CanUseTerminal(session) || session?.Review == null ? [] :
            (Extensions ?? []).Where(e => e?.TargetId == session.TargetId && e is { Valid: true })
                .DistinctBy(e => e.Id).ToArray();

    /// <summary>Return distinct model identifiers available to the picker.</summary>
    public string[] GetModelChoices() => (Models ?? []).Where(item => !string.IsNullOrWhiteSpace(item))
        .Distinct(StringComparer.Ordinal).ToArray();

    public string? SelectModel(string? previous)
    {
        var choices = GetModelChoices();
        if (choices.Length <= 1) return null;
        return previous != null && choices.Contains(previous, StringComparer.Ordinal) ? previous :
            choices.FirstOrDefault(item => item == Model);
    }

    [JsonIgnore]
    public bool Available => Enabled && Version == 1 && (CanCreate || CanReview);

    [JsonIgnore]
    public bool CanRunRoutines => Available && Routines && CanCreate && Targets?.Length > 0;

    public bool CanInspectCi(CodeSession? session)
        => Available && CanReview && Ci && session?.Github == true && !string.IsNullOrWhiteSpace(session.Pushed);

    public bool CanChooseModel(CodeSession? session)
        => Available && CanCreate && GetModelChoices().Length > 1 &&
           (session == null || TurnModels && (session.CanContinue || session.CanQueue));

    public bool CanEdit(CodeSession? session)
        => Available && Interactive && session is { State: "review", AccessMode: not "read" } &&
           (session.TargetId == null || Targets?.Any(target => target.Id == session.TargetId && target.Interactive) == true);

    public bool CanStageHunks(CodeSession? session) =>
        ReviewScopes && CanEdit(session) && session?.TargetId != null &&
        Allows(session, "stageHunk") && Allows(session, "unstageHunk");

    public bool CanUseLocalDebugger(CodeSession? session)
        => CanEdit(session) && session?.TargetId is { } id &&
           Targets?.Any(target => target.Id == id && target.Local && target.Shell) == true;

    public bool CanUseTerminal(CodeSession? session)
        => CanEdit(session) && session?.TargetId is { } id &&
           Targets?.Any(target => target.Id == id && !target.Local) == true;

    public bool Allows(CodeSession? session, string action)
        => !(action == "rerun" && (session?.CheckConfigured == false || session?.Failure?.Outcome is "unknown" or "unconfigured")) &&
           session?.AccessMode != "read" && (action is "snapshot" or "recover"
            ? Available && CanReview && Interactive && session is { Version: > 0 } &&
              session.RecoveryRevision(action) != null && Actions?.Contains(action, StringComparer.Ordinal) == true &&
              Targets?.Any(target => target.Id == session.TargetId && target.Interactive) == true
            : Available && CanReview && session is { State: "review", Version: > 0 } &&
           !string.IsNullOrWhiteSpace(session.Review?.Revision) && Actions?.Contains(action, StringComparer.Ordinal) == true &&
           (action switch
           {
               "commit" or "push" or "draft" or "ready" or "merge" => session.CanPublish(action, paired: false),
               _ => true
           }));
}

public sealed record CodeTarget(string Id, string Name, string Branch, string Host, bool Shell = false,
    bool Interactive = false, bool Local = false)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? AccessModes { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? BaseBranches { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? RelatedTargetIds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AgentDebug { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? AutoApproveTools { get; init; }

    [JsonIgnore]
    public string Caption => $"{Name} · {Host} · {Branch}";
}
