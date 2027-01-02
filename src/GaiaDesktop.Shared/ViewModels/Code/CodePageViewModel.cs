using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.Code;

public sealed record CodeSessionChoice(CodeSession Session, string TaskLocation, string TaskStatus)
{
    public bool Archived { get; init; }
    public bool NeedsAttention { get; init; }
    public string Updated => $"{Session.UpdatedAt.ToLocalTime():g}";

    public string Description => $"{Session.Title}\n{TaskLocation} · {Session.Branch}\n{TaskStatus} · {Updated}";

    public static string Status(CodeSession? task) => task switch
    {
        { } session when session.Attention() == "approval" => "Approval needed",
        { } session when session.Attention() == "question" => "Question to answer",
        { State: "review" } session when session.Attention() == "failure" => "Checks failed",
        _ => task?.StateLabel ?? ""
    };
}

public sealed partial class CodePageViewModel(CodeSessionsClient client, IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens) : ObservableObject
{
    private sealed record Mutation(string? SessionId, long? Version, string? TargetId, string? Prompt, bool Stop,
        string? Action = null, string? Revision = null, string? Path = null, int? Line = null,
        string? Model = null, string? Attempt = null, CodeReasoning Reasoning = default, string? BranchName = null,
        string? GithubHead = null, string? FailureId = null);

    private readonly Dictionary<string, string> pendingInput = new(StringComparer.Ordinal);
    private (Mutation Action, Guid Key)? retry;
    private readonly record struct RoutineDecision(string Id, string Revision, string? Cancel, int? Interval, int? Limit);
    private (RoutineDecision Action, Guid Key)? pendingRoutine;

    public CodeRoutine[] Routines { get; private set; } = [];

    public bool CanLoadRoutines => CanChangeTask && owner == Scope && Access?.CanRunRoutines == true;

    public async Task<CodeRepositoryCatalog?> ListGithubAsync(int page, CancellationToken token)
    {
        if (Access is not { CanManageRepositories: true } access || owner != Scope) return null;
        CodeRepositoryCatalog? result = null;
        await ExecuteAsync(async () =>
        {
            var catalog = await client.GitHubRepositoriesAsync(access, page: page, token: token);
            return () => result = catalog;
        }, token);
        return result;
    }

    public async Task<bool> ImportGithubAsync(CodeGitHubRepository repository, CancellationToken token)
    {
        if (!CanChangeTask || Access is not { CanManageRepositories: true } access || owner != Scope) return false;
        var imported = await ExecuteAsync(async () =>
        {
            await client.ImportRepositoryAsync(access, repository, token);
            return () => Notice = null;
        }, token);
        return imported && !token.IsCancellationRequested && owner == Scope && await RefreshAsync(token);
    }

    public Task<bool> LoadRoutinesAsync(CancellationToken token)
    {
        if (!CanLoadRoutines) return Task.FromResult(false);
        return ExecuteAsync(async () =>
        {
            var list = await client.RoutinesAsync(token);
            return () => Routines = list.Where(item => item.Target(Access) != null).ToArray();
        }, token);
    }

    public Task<bool> RunRoutineAsync(CodeRoutine routine, CancellationToken token)
    {
        if (!CanLoadRoutines || !Routines.Contains(routine) || routine.Target(Access) == null || !routine.CanRunNow)
            return Task.FromResult(false);

        var key = RequestId(new(routine.Id, routine.Revision, null, null, null));
        return ExecuteAsync(async () =>
        {
            var result = await client.RunRoutineAsync(routine, key, token);
            return () =>
            {
                pendingRoutine = null;
                Accept(result);
            };
        }, token, refreshOnConflict: true);
    }

    public Task<bool> ChangeScheduleAsync(CodeRoutine routine, int? interval, int? limit, CancellationToken token)
    {
        if (!CanLoadRoutines || !Routines.Contains(routine) || routine.Target(Access) == null ||
            (routine.Schedule == null ? !CodeSchedule.InBounds(interval ?? 0, limit ?? 0) : interval != null || limit != null))
            return Task.FromResult(false);
        var key = RequestId(new(routine.Id, routine.Revision, routine.Schedule?.Id, interval, limit));
        return ExecuteAsync(async () =>
        {
            var result = routine.Schedule != null
                ? await client.CancelScheduleAsync(routine, key, token)
                : await client.ScheduleAsync(routine, key, interval!.Value, limit!.Value, token);
            return () =>
            {
                pendingRoutine = null;
                Routines = result.Where(item => item.Target(Access) != null).ToArray();
                Notice = null;
            };
        }, token, refreshOnConflict: true);
    }

    private Guid RequestId(RoutineDecision action)
    {
        if (pendingRoutine is { } last && last.Action == action) return last.Key;
        var id = Guid.NewGuid();
        pendingRoutine = (action, id);
        return id;
    }

    public async Task<CodeCiReport?> HostedChecksAsync(CancellationToken token)
    {
        if (Busy || owner != Scope || Detail is not { } selected || Access?.CanInspectCi(selected) != true) return null;
        CodeCiReport? evidence = null;
        bool success = await ExecuteAsync(async () =>
        {
            var report = await client.HostedChecksAsync(selected, token);
            return () => evidence = report;
        }, token);
        return success && selected == Detail ? evidence : null;
    }

    private (string Endpoint, long? Generation)? owner;
    private int visit;

    public CodeCapabilities? Access { get; private set; }

    public CodeSession[] Sessions { get; private set; } = [];

    public CodeProjects? Projects { get; private set; }

    public CodeSessionChoice[] Choices(string? search = null)
    {
        var query = search?.Trim();
        var labels = (Projects?.Projects ?? []).ToDictionary(project => project.Id, project => project.Name);
        var assignments = (Projects?.Items ?? []).ToDictionary(item => item.SessionId);
        return Sessions.OrderByDescending(item => assignments.GetValueOrDefault(item.Id)?.Pinned == true)
            .ThenByDescending(item => item.UpdatedAt)
            .Select(item =>
            {
                var entry = assignments.GetValueOrDefault(item.Id);
                var group = entry?.ProjectId == null ? null : labels.GetValueOrDefault(entry.ProjectId);
                var archived = Access?.Archive == true && item.Archived(entry);
                var state = archived ? "Archived" :
                    pendingInput.GetValueOrDefault(item.Id) ?? CodeSessionChoice.Status(item);
                var location = $"{(entry?.Pinned == true ? "★ " : "")}{(group == null ? "" : group + " / ")}{item.Repository} · {item.Host}";
                return new CodeSessionChoice(item, location, state)
                {
                    Archived = archived,
                    NeedsAttention = !archived && item.NeedsAttention(entry)
                };
            })
            .Where(choice => string.IsNullOrEmpty(query)
                || choice.Session.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || choice.Session.Branch.Contains(query, StringComparison.OrdinalIgnoreCase)
                || choice.TaskLocation.Contains(query, StringComparison.OrdinalIgnoreCase)
                || choice.TaskStatus.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public CodeSession? Detail { get; private set; }

    public static string ReviewHeading(CodeReview? review)
    {
        if (review == null) return "";
        var heading = review.Files?.Length switch
        {
            1 => "1 changed file",
            > 1 => $"{review.Files.Length} changed files",
            _ => "Review changes"
        };
        if (review.Checks is { Length: > 0 } checks)
        {
            var passed = checks.Count(check => check?.Status == "passed");
            heading += checks.Length == 1 && passed == 1
                ? " · 1 check passed" : $" · {passed} of {checks.Length} checks passed";
        }

        return review.Truncated ? $"{heading} · Partial" : heading;
    }

    public bool Busy { get; private set; }

    public string? WorkspaceNotice { get; private set; }

    private const string AgentOffline = "Local Agent unavailable. Retrying automatically while this page stays open.";
    private const string Interrupted = "Connection interrupted. Retrying automatically…";
    public bool ShouldPoll => Detail?.InProgress == true || (LocalReview && WorkspaceNotice == AgentOffline);

    public bool LocalReview => Access?.WorktreeStatus == true && Detail != null &&
        (Detail is { State: "review", Review: not null } || Access.CanRetryCheck(Detail))
        && Access.Targets?.Any(item => item.Id == Detail.TargetId && item.Local) == true;

    public Task<bool> VerifyWorkspaceAsync(CancellationToken token)
    {
        if (!LocalReview || Detail is not { } selected || Busy) return Task.FromResult(false);
        return ExecuteAsync(async () =>
        {
            try
            {
                var current = await client.IsWorktreeCurrentAsync(selected, token);
                return () => WorkspaceNotice = current ? null :
                    "The worktree changed since the last review. Rerun checks before approving a commit.";
            }
            catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                return () => WorkspaceNotice = AgentOffline;
            }
        }, token);
    }

    public string? Notice
    {
        get => checkUnconfirmed ? "The check was not confirmed. Refresh tasks and review activity before trying again." : field;
        private set;
    }

    public bool CanWrite => Access?.CanCreate == true && owner == Scope;

    public bool CanCompose => CanWrite && (Detail == null ? Access?.CanStartSession == true :
        Detail.CanContinue || Detail.CanQueue);

    public bool CanSend => CanCompose && CanChangeTask;

    public CodeReasoningPicker Reasoning { get; } = new();

    public void RefreshReasoning(string? model) => Reasoning.Refresh(CanCompose ? Access : null, Detail, model);

    public bool CanStop => CanWrite && CanChangeTask && Detail?.CanStop == true;

    private (string, long?) Scope => (endpoint.ApiBaseUrl, (tokens as IGaiaAuthorizationNotifications)?.AuthorizationGeneration);

    public void Close()
    {
        visit++;
        owner = null;
        Access = null;
        Reasoning.Refresh(null, null, null);
        Projects = null;
        Routines = [];
        pendingRoutine = null;
        Detail = null;
        WorkspaceNotice = null;
        Sessions = [];
        pendingInput.Clear();
        retry = null;
        checkUnconfirmed = false;
        Notice = null;
        Busy = false;
        OnPropertyChanged(string.Empty);
    }

    public void NewSession()
    {
        if (!CanChangeTask || !CanWrite) return;
        Detail = null;
        WorkspaceNotice = null;
        Notice = null;
        OnPropertyChanged(string.Empty);
    }

    public Task<bool> RefreshAsync(CancellationToken token)
    {
        if (owner != Scope)
        {
            Close();
            owner = Scope;
        }

        return ExecuteAsync(async () =>
        {
            var access = Access == null ? await client.DiscoverAsync(token) : await client.RefreshCapabilitiesAsync(token);
            if (access?.CanReview != true)
                return () => Unavailable();

            Guard(token);
            var sessions = await client.ListAsync(token);
            Guard(token);
            var projects = access.Projects || access.Archive ? await client.ProjectsAsync(token) : null;
            Guard(token);
            var existing = sessions.FirstOrDefault(item => item.Id == Detail?.Id);
            var detail = existing is null ? null : await client.GetAsync(existing.Id, token);
            return () => ApplyRefresh(access, sessions, projects, existing, detail);
        }, token);
    }

    private void ApplyRefresh(CodeCapabilities access, CodeSession[] sessions, CodeProjects? projects,
        CodeSession? existing, CodeSession? detail)
    {
        Access = access;
        Routines = [];
        if (Detail is { } prior && detail != null && (prior.Version > detail.Version || existing?.Version > detail.Version))
        {
            Notice = "Refresh again to load the latest session.";
            return;
        }

        checkUnconfirmed = false;
        Projects = projects;
        pendingInput.Clear();
        Sessions = sessions.Select(ListEntry).ToArray();
        if (detail == null && Detail != null)
        {
            Detail = null;
            WorkspaceNotice = null;
            retry = null;
            Notice = "That session is no longer available.";
        }
        else if (detail != null)
            Accept(detail);
    }

    public async Task PollAsync(CancellationToken token)
    {
        if (Busy || owner != Scope || !ShouldPoll || Detail is not { } current) return;
        var ticket = visit;
        bool Superseded() => Busy || ticket != visit || token.IsCancellationRequested || Detail != current;

        try
        {
            if (!current.InProgress)
            {
                var fresh = await client.IsWorktreeCurrentAsync(current, token);
                if (Superseded() || owner != Scope || !ShouldPoll) return;

                WorkspaceNotice = fresh ? null : "The worktree changed since the last review. Rerun checks before approving a commit.";
                OnPropertyChanged(string.Empty);
                return;
            }

            var next = await client.GetAsync(current.Id, token);
            if (!Superseded() && owner == Scope) ApplyPoll(current, next);
        }
        catch (Exception error) when (error is HttpRequestException or GaiaApiException or JsonException or OperationCanceledException)
        {
            if (!Superseded()) HandlePollError(error, current);
        }
    }

    private void ApplyPoll(CodeSession current, CodeSession next)
    {
        if (next.Version <= current.Version && Notice != Interrupted) return;

        if (Notice == Interrupted) Notice = null;
        if (next.Version > current.Version) Accept(next);
        OnPropertyChanged(string.Empty);
    }

    private bool AccessLost(Exception error) => owner != Scope || error is
        GaiaApiException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound }
        or HttpRequestException { StatusCode: HttpStatusCode.Unauthorized };

    private void HandlePollError(Exception error, CodeSession current)
    {
        if (AccessLost(error))
            Unavailable();
        else if (current.InProgress && Notice == null)
        {
            Notice = Interrupted;
            OnPropertyChanged(string.Empty);
        }
    }

    public Task<bool> OpenAsync(string id, CancellationToken token)
    {
        bool known = Sessions.Any(item => item.Id == id) ||
            Access?.CanRunRoutines == true && Routines.Any(item => item.RecentRuns?.Any(run => run.Id == id) == true);
        if (!CanChangeTask || Access?.CanReview != true || !known)
            return Task.FromResult(false);

        return ExecuteAsync(async () =>
        {
            var detail = await client.GetAsync(id, token);
            return () => Accept(detail);
        }, token);
    }

    public string? BranchError(CodeTarget? target, string? branch)
    {
        if (string.IsNullOrWhiteSpace(branch)) return null;
        if (target == null || Detail != null && Access?.CanAttachRepository(Detail) != true || Access?.CustomBranches != true)
            return "Clear the task branch to use the server’s automatic name.";
        if (string.Equals(branch, target.Branch, StringComparison.OrdinalIgnoreCase))
            return "Choose a task branch different from the base branch.";
        if (branch.Length > 128 || branch.Any(char.IsWhiteSpace))
            return "Use up to 128 characters without spaces, such as feature/calendar.";

        return null;
    }

    public Task<bool> SendAsync(string? targetId, string prompt, CancellationToken token)
        => SendAsync(targetId, prompt, null, token);

    public Task<bool> SendAsync(string? targetId, string prompt, string? model, CancellationToken token)
        => SendAsync(targetId, prompt, model, null, token);

    public Task<bool> SendAsync(string? targetId, string prompt, string? model, CodeEffortOption? effort, CancellationToken token)
        => SendAsync(targetId, prompt, model, effort, null, token);

    public Task<bool> SendAsync(string? targetId, string prompt, string? model, CodeEffortOption? effort,
        string? branch, CancellationToken token)
    {
        if (model != null && (Access?.CanChooseModel(Detail) != true || Access.SelectModel(model) != model)) return Task.FromResult(false);
        var target = Access?.Targets?.FirstOrDefault(item => item.Id == targetId);
        if (!CanSend || Access == null || string.IsNullOrWhiteSpace(prompt) || !CanUseTarget(targetId, target) ||
            BranchError(target, branch) != null)
            return Task.FromResult(false);

        CodeReasoning reasoning = default;
        var effective = CodeReasoningPicker.EffectiveModel(Access, Detail, model);
        if (effort?.Level is { } level)
        {
            if (effective == null || !Access.EffortsFor(effective).Contains(level, StringComparer.Ordinal))
                return Task.FromResult(false);

            reasoning = CodeReasoning.Select(Access, effective, level);
        }
        else if (effort != null && Detail?.ReasoningEffort != null && Detail.Model == effective &&
                 Access.ReasoningEfforts != null)
        {
            reasoning = CodeReasoning.Automatic;
        }

        return SubmitAsync(new(Detail?.Id, Detail?.Version, Detail is null or { ChatOnly: true } ? targetId : null, prompt.Trim(), false,
            Model: model, Attempt: Detail?.CanQueue == true ? Detail.Attempt : null, Reasoning: reasoning,
            BranchName: string.IsNullOrWhiteSpace(branch) ? null : branch, GithubHead: Detail?.FollowUpGithubHead), token);
    }

    private bool CanUseTarget(string? id, CodeTarget? target) => Detail switch
    {
        null => id == null ? Access?.RepositoryOptional == true : target != null,
        { ChatOnly: true } when id != null => target != null && Access?.CanAttachRepository(Detail) == true,
        _ => true
    };

    public Task<bool> StopAsync(CancellationToken token)
        => CanStop && Detail != null
            ? SubmitAsync(new(Detail.Id, Detail.Version, null, null, true, Attempt: Detail.Attempt), token)
            : Task.FromResult(false);

    public bool Allows(string action) => CanChangeTask && owner == Scope && Access?.Allows(Detail, action) == true
        && (WorkspaceNotice == null || action is not ("commit" or "push" or "draft" or "ready" or "merge"));

    public bool CanPair => CanChangeTask && owner == Scope && Access?.CanPair == true;

    public string? PairingEndpoint => Uri.TryCreate(endpoint.ApiBaseUrl, UriKind.Absolute, out var api)
        && api.UserInfo.Length == 0 && api.Query.Length == 0 && api.Fragment.Length == 0
        ? api.AbsoluteUri.TrimEnd('/') : null;

    public bool NeedsDeviceSignIn { get; private set; }

    public async Task<CodeDevice[]?> DevicesAsync(CancellationToken token, CodeDevice? selected = null,
        bool remove = false, bool untilRemoved = false)
    {
        if (!CanPair || selected == null && remove) return null;

        NeedsDeviceSignIn = false;
        CodeDevice[]? devices = null;
        var ok = await ExecuteAsync(async () =>
        {
            try
            {
                var next = await UpdateDevicesAsync(selected, remove, untilRemoved, token);
                return () => devices = next;
            }
            catch (GaiaApiException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Conflict or HttpStatusCode.NotFound)
            {
                return () =>
                {
                    NeedsDeviceSignIn = ex.Reason is "recent_login" or "stronger_authentication" or "phishing_resistant";
                    Notice = NeedsDeviceSignIn
                        ? "Sign in again with the required verification, then reopen Paired devices."
                        : "Device information changed or is unavailable. Reopen Paired devices to refresh.";
                };
            }
        }, token);
        return ok ? devices : null;
    }

    private Task<CodeDevice[]> UpdateDevicesAsync(CodeDevice? selected, bool remove, bool untilRemoved,
        CancellationToken token)
    {
        if (selected == null) return client.ListDevicesAsync(token);
        return remove ? client.RemoveDeviceAsync(selected.Id, token)
            : client.ApproveDeviceAsync(selected, untilRemoved, token);
    }

    public async Task<CodePairing?> PairAsync(CancellationToken token)
    {
        if (!CanPair) return null;

        CodePairing? pairing = null;
        bool ok = await ExecuteAsync(async () =>
        {
            var ticket = await client.IssuePairingAsync(token);
            return () => pairing = ticket;
        }, token);
        return ok && pairing?.ExpiresAt > DateTimeOffset.UtcNow && !string.IsNullOrWhiteSpace(pairing.Code) ? pairing : null;
    }

    public Task<bool> ActAsync(CodeSession reviewed, string action, string? body, string? path, int? line, CancellationToken token)
    {
        if (!Allows(action) || reviewed != Detail ||
            (action == "merge" && body != reviewed.Branch) || (action == "ready" && body != null))
            return Task.FromResult(false);

        return SubmitAsync(new(reviewed.Id, reviewed.Version, null, body, false, action,
            reviewed.RecoveryRevision(action) ?? reviewed.Review?.Revision, path, line), token);
    }

    private Task<bool> SubmitAsync(Mutation action, CancellationToken token)
    {
        var key = retry is { } previous && previous.Action == action ? previous.Key : Guid.NewGuid();
        retry = (action, key);
        return ExecuteAsync(async () =>
        {
            var detail = action switch
            {
                { Action: "retryCheck" } => await SubmitCheckAsync(key, Detail!, token),
                { Action: { } name } => await client.ActAsync(key, Detail!, name, action.Prompt, action.Path, action.Line, token),
                { SessionId: null, TargetId: null } => await client.StartChatAsync(Access!, key, action.Prompt!,
                    new(action.Model, action.Reasoning), token),
                { SessionId: null } => await client.CreateTurnAsync(key, action.TargetId, action.Prompt!,
                    new CodeTurnOptions(action.Model, action.Reasoning),
                    new CodeAgentOptions(null) { BranchName = action.BranchName }, token),
                { Stop: true } => await client.StopAttemptAsync(action.SessionId, key, action.Version!.Value, action.Attempt, token),
                { TargetId: { } target } => await client.AttachRepositoryAsync(Access!, Detail!, key,
                    new CodeRepositorySelection(target, action.BranchName), action.Prompt!, new(action.Model, action.Reasoning), token),
                _ => await client.SubmitTurnAsync(action.SessionId, key, action.Version!.Value, action.Prompt!,
                    new CodeTurnOptions(action.Model, action.Reasoning) { GithubHead = action.GithubHead }, action.Attempt, token)
            };

            return () =>
            {
                checkUnconfirmed = false;
                retry = null;
                Accept(detail);
            };
        }, token, refreshOnConflict: true);
    }

    // The session picker only needs identity and status. Keep large payloads on the active task.
    private CodeSession ListEntry(CodeSession session)
    {
        if (session.Approval != null || session.Question != null)
            pendingInput[session.Id] = CodeSessionChoice.Status(session);
        else
            pendingInput.Remove(session.Id);

        var reason = session.Attention();
        return session with
        {
            Message = null,
            AttentionReason = reason == "none" ? session.AttentionReason : reason,
            Review = null,
            Comments = null,
            History = null,
            DebugEvidence = null,
            Steering = null,
            Approval = null,
            Question = null,
            Checkpoints = null,
            QueuedAttachments = null,
            RelatedTasks = null
        };
    }

    private void Accept(CodeSession detail)
    {
        var current = Sessions.FirstOrDefault(item => item.Id == detail.Id);
        if (current?.Version > detail.Version || (Detail?.Id == detail.Id && Detail.Version > detail.Version))
        {
            Notice = "The session has changed. Refresh to see the latest review.";
            return;
        }

        if (Detail == null || Detail.Id != detail.Id || Detail.Version != detail.Version) WorkspaceNotice = null;
        Detail = detail;
        Sessions = Sessions.Where(item => item.Id != detail.Id)
            .Append(ListEntry(detail))
            .OrderByDescending(item => item.UpdatedAt)
            .ToArray();
    }

    private void Guard(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (owner != Scope)
            throw new OperationCanceledException(token);
    }

    private async Task<bool> ExecuteAsync(Func<Task<Action>> operation, CancellationToken token, bool refreshOnConflict = false)
    {
        if (Busy || owner == null) return false;
        int ticket = visit;
        Busy = true;
        Notice = null;
        OnPropertyChanged(string.Empty);
        try
        {
            Guard(token);
            var apply = await operation();
            Guard(token);
            if (ticket != visit) return false;
            apply();
            return Notice == null;
        }
        catch (Exception error) when (error is HttpRequestException or GaiaApiException or JsonException
            or OperationCanceledException or ArgumentException or IOException)
        {
            if (ticket != visit || token.IsCancellationRequested) return false;
            await HandleOperationErrorAsync(error, refreshOnConflict, ticket, token);
            return false;
        }
        finally
        {
            if (ticket == visit)
            {
                Busy = false;
                OnPropertyChanged(string.Empty);
            }
        }
    }

    private void Unavailable()
    {
        Close();
        Notice = "Code sessions aren't available for this account.";
        OnPropertyChanged(string.Empty);
    }

    private async Task HandleOperationErrorAsync(Exception error, bool refreshOnConflict, int ticket, CancellationToken token)
    {
        if (AccessLost(error))
            Unavailable();
        else if (refreshOnConflict && error is GaiaApiException { StatusCode: HttpStatusCode.Conflict })
        {
            retry = null;
            Busy = false;
            if (await RefreshAsync(token) && ticket == visit)
                Notice = "The session changed. Review the latest state before trying again.";
        }
        else
            Notice = "Couldn't confirm the session state. Refresh or try again.";
    }
}
