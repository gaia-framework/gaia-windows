using System.Collections.ObjectModel;
using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Core;
using Gaia.Sdk.Subagents;
using GaiaDesktop.Shared.Services.Subagents;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Shared.Services.Media;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed record TeamParent(string Id, string Title, string Status, bool HasBoard)
{
    public string Label => $"{Title}  ·  {TeamLabels.State(Status)}";
}

public sealed partial class TeamEvidence(TeamInput source, string text) : ObservableObject
{
    public TeamInput Source { get; } = source;
    public string Text { get; } = text;

    [ObservableProperty]
    public partial bool Include { get; set; }
}

public sealed partial class AgentTeamBoardViewModel(
    IAgentTeamsClient client, ISubagentsService subagents, IReadOnlyList<TeamParent> parents,
    ObservableCollection<SubagentWorkerViewModel> workers, IAssistantService? assistants = null,
    bool canInspectRuns = false, IMediaService? media = null) : ObservableObject, IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private sealed record PendingMutation(string ParentId, string TaskKey, string Action, string Signature,
        string Key, Func<string, CancellationToken, Task> Send);

    private readonly List<PendingMutation> pending = [];
    private CancellationTokenSource? polling;
    private Task parentRefresh = Task.CompletedTask;
    private TeamTask? selectedTask;
    private TeamParent? parent;
    private TeamBoard? board;
    private int cursor;
    private (int Revision, string Key)? editing;

    public IReadOnlyList<TeamParent> Parents => parents;

    public bool MultipleParents => Parents.Count > 1;

    public ObservableCollection<SubagentWorkerViewModel> Workers => workers;

    public ObservableCollection<TeamEventRow> Events { get; } = [];

    public bool CanInspectRuns => canInspectRuns;

    public sealed record TeamEventRow(string Text, string Detail, string? Reason, TeamAttempt? Target)
    {
        public bool CanOpen => Target != null;
    }

    public TeamParent? Parent
    {
        get => parent;
        set
        {
            if (Busy || value == null || !SetProperty(ref parent, value)) return;
            OnPropertyChanged(nameof(RetryLabel));
            board = null;
            FocusMessages = false;
            cursor = 0;
            Events.Clear();
            Notice = "";
            MoreEvents = false;
            ClearEditor();
            ShowBoard(null, null);
            parentRefresh = RefreshAsync();
        }
    }

    public TeamTask? SelectedTask
    {
        get => selectedTask;
        set
        {
            if (!SetProperty(ref selectedTask, value)) return;
            Reason = Finding = "";
            SummaryFinding = value == null ? null : FindingEditor();
            AdditionalFindings.Clear();
            if (CanAccept)
            {
                foreach (var key in value?.RequiredFindings ?? [])
                {
                    if (key == "summary") continue;
                    var required = FindingEditor();
                    required.Key = key;
                    AdditionalFindings.Add(required);
                }
            }
            RevisedInstructions = value?.Instructions ?? "";
            Evidence = value == null ? [] : Tasks.Where(prerequisite => value.DependsOn.Contains(prerequisite.Key))
                .SelectMany(prerequisite => (prerequisite.Findings ?? []).Select(finding =>
                    new TeamEvidence(new(prerequisite.Key, prerequisite.Revision, finding.Key),
                        $"{prerequisite.Key} · {finding.Key} — {finding.Text}{ArtifactLabel(finding)}"))).ToArray();
            NotifySelection();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Ready))]
    public partial bool Busy { get; private set; }

    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<TeamTask> Tasks { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<TeamEvidence> Evidence { get; private set; } = [];

    [ObservableProperty]
    public partial string Objective { get; set; } = "";

    [ObservableProperty]
    public partial string TaskKey { get; set; } = "";

    [ObservableProperty]
    public partial string RoleName { get; set; } = "";

    [ObservableProperty]
    public partial string Instructions { get; set; } = "";

    [ObservableProperty]
    public partial string Acceptance { get; set; } = "";

    [ObservableProperty]
    public partial bool AllowMessages { get; set; }

    [ObservableProperty]
    public partial string Reason { get; set; } = "";

    [ObservableProperty]
    public partial string Finding { get; set; } = "";

    [ObservableProperty]
    public partial string RevisedInstructions { get; set; } = "";

    [ObservableProperty]
    public partial bool Messaging { get; private set; }

    [ObservableProperty]
    public partial bool MoreEvents { get; private set; }

    public bool Ready => !Busy;

    public bool CanPlan => board == null && Parent is { HasBoard: false, Status: "running" or "queued" };

    public bool Active => board?.Status == "active" || CanPlan;

    // A sealed board is read-only while the parent finishes. Keep observing until its final state arrives.
    public bool ShouldPoll => Active || board?.Status == "sealed";

    public bool HasTasks => Tasks.Count > 0;

    private PendingMutation? Unconfirmed => pending.FirstOrDefault(item => item.ParentId == parent?.Id);

    public string RetryLabel => Unconfirmed is { } item ? $"Retry {item.Action} for {item.TaskKey}" : "";

    public bool CanInspect(string workerId)
    {
        if (Workers.Any(worker => worker.Id == workerId)) return true;
        Notice = "This worker’s history is unavailable. Refresh the team and try again.";
        return false;
    }

    private bool AttemptsRemaining => SelectedTask is not { } task ||
        task.Attempts.Count < Math.Min(task.MaxAttempts ?? int.MaxValue, EffectiveLimits?.MaxAttempts ?? int.MaxValue);

    public bool CanAssign => Active && SelectedTask is { State: "ready" } task && AttemptsRemaining && AssignmentBlocker(task) == null;

    public bool CanStop => Active && SelectedTask?.State == "assigned" && SelectedTask.Attempts.Count > 0;

    public bool CanDecide => Active && SelectedTask?.State is "review" or "blocked" or "ready" or "waiting";

    private static TeamAttempt? Latest(TeamTask? task) => task?.Attempts is { Count: > 0 } attempts ? attempts[^1] : null;

    private TeamAttempt? LatestAttempt => Latest(SelectedTask);

    public bool CanAccept => CanDecide && SelectedTask?.State == "review" && LatestAttempt?.Status == "completed";

    public string SummaryHeader => SelectedTask?.RequiredFindings?.Contains("summary") == true
        ? "Summary finding (required)" : "Summary finding (optional)";

    public bool CanRevise => CanDecide && SelectedTask?.Attempts.Count > 0 && AttemptsRemaining;

    public bool CanEdit => CanDecide && SelectedTask?.State != "review";

    public int AcceptedCount => Tasks.Count(task => task.State == "accepted");

    public string Summary
    {
        get
        {
            if (board == null)
            {
                if (CanPlan)
                    return "Add a task to start a plan.";

                return "No team plan was created.";
            }

            return $"{TeamLabels.State(board.Status)}  ·  {AcceptedCount} of {Tasks.Count} accepted";
        }
    }

    private string RoleNameFor(string key) => board?.Roles.FirstOrDefault(role => role.Key == key)?.Name ?? key;

    public string TaskSummary => SelectedTask is { } task ? $"{task.Key}  ·  {TeamLabels.State(task.State)}  ·  {RoleNameFor(task.Role)}" : "";

    public IReadOnlyList<TeamDependency> Links => Tasks.Where(item => SelectedTask?.DependsOn.Contains(item.Key) == true)
        .Select(item => new TeamDependency(item)).ToArray();

    public IReadOnlyList<TeamDependency> Dependents => Tasks.Where(item => SelectedTask != null && item.DependsOn.Contains(SelectedTask.Key))
        .Select(item => new TeamDependency(item)).ToArray();

    public bool HasLinks => Links.Count > 0;

    public bool HasDependents => Dependents.Count > 0;

    public string NotePolicy => SelectedTask?.AllowMessages == true
        ? "This task allows peer messages with other opted-in tasks." : "";

    public string AssignmentHint
    {
        get
        {
            if (SelectedTask != null && board?.Roles.FirstOrDefault(role => role.Key == SelectedTask.Role) is { } role)
            {
                if (role.SubagentId is { } id)
                    return $"Reuse {WorkerName(id)} and its history.";

                return $"Start a fresh worker for {role.Name}.";
            }

            return "";
        }
    }

    public sealed record TeamApproval(string Label, TeamAttempt Target);

    public IReadOnlyList<TeamApproval> Approvals => Tasks.Where(task => task.State == "assigned").SelectMany(task => task.Attempts
        .Where(attempt => Workers.Any(worker => worker.Id == attempt.SubagentId &&
            worker.CurrentRunId == attempt.ChildRunId && worker.StatusLabel == "Needs approval"))
        .Select(attempt => new TeamApproval($"Review {task.Key} · {WorkerName(attempt.SubagentId)}", attempt))).ToArray();

    public bool NoReviews => !NeedsReview && !NeedsApproval;

    public bool NeedsApproval => Approvals.Count != 0;

    public string EvidenceSummary
    {
        get
        {
            if (SelectedTask is not { } task)
                return "";

            var attempts = task.Attempts.Reverse().Select(attempt => AttemptSummary(task, attempt));
            var findings = (task.Findings ?? []).Select(FindingSummary);
            return string.Join(Environment.NewLine, attempts.Concat(findings));
        }
    }

    private string AttemptSummary(TeamTask task, TeamAttempt attempt)
    {
        var lines = new[]
        {
            $"Attempt {attempt.Attempt}  ·  {TeamLabels.State(attempt.Status)}  ·  {WorkerName(attempt.SubagentId)}",
            string.IsNullOrWhiteSpace(attempt.Model) ? null : $"Model · {attempt.Model}",
            string.IsNullOrWhiteSpace(attempt.FallbackReason) ? null : $"Fallback · {TeamLabels.Fallback(attempt.FallbackReason)}",
            attempt.Role != null && attempt.Role != task.Role ? $"Original role · {attempt.Role}" : null,
            attempt.Acceptance != null && attempt.Acceptance != task.Acceptance ? $"Original criteria · {attempt.Acceptance}" : null,
            attempt.Instructions != null && attempt.Instructions != task.Instructions ? $"Original instructions · {attempt.Instructions}" : null,
            OriginalRequirements(attempt),
            attempt.Result,
            attempt.ResultTruncated == true ? "Preview only. Open this attempt for the full result." : null,
            attempt.Reason,
            attempt.Inputs.Count > 0
                ? "Inputs — " + string.Join(", ", attempt.Inputs.Select(input => $"{input.TaskKey} / {input.FindingKey} (revision {input.Revision})"))
                : null
        };
        return string.Join(Environment.NewLine, lines.Where(item => !string.IsNullOrWhiteSpace(item)));
    }

    private static string FindingSummary(TeamFinding finding)
    {
        var summary = $"{finding.Key} — {finding.Text}" + ArtifactLabel(finding);
        if (finding.MediaIds is not { Count: > 0 } mediaIds)
            return summary;

        var unit = mediaIds.Count == 1 ? "item" : "items";
        return $"{summary} · {mediaIds.Count} media {unit} in the attempt";
    }

    public string Roles => board == null ? "" : string.Join(Environment.NewLine, board.Roles.Select(role =>
    {
        var name = role.SubagentId == null ? "Fresh worker" : WorkerName(role.SubagentId);
        var assistant = Assistants.FirstOrDefault(option => option.Id == role.AssistantId)?.Label;
        var model = Workers.FirstOrDefault(worker => worker.Id == role.SubagentId)?.ProviderModelLabel;
        return string.Join(" · ", new[] { role.Name, name == role.Name ? null : name,
            role.AssistantId == null ? model ?? "Parent model" : assistant ?? "Saved assistant",
            role.FallbackModels is { Count: > 0 } choices ? "Fallback order · " + string.Join(" → ", choices) : null }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
    }));

    public sealed record PeerMessage(string Route, string Delivery, string Text, string Reply,
        TeamAttempt? Sender, TeamAttempt? Recipient)
    {
        public bool HasSender => Sender != null;
        public bool HasRecipient => Recipient != null;
    }

    public IReadOnlyList<PeerMessage> Notes => MessageRows(false);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Conversations))]
    [NotifyPropertyChangedFor(nameof(NoNotes))]
    public partial bool FocusMessages { get; set; }

    public string FocusLabel => $"Only messages for {SelectedTask?.Key}";

    public IReadOnlyList<PeerMessage> Conversations => MessageRows(true);

    public bool NoNotes => board == null || !board.Notes.Any(IsVisibleMessage);

    public string MessageLink
    {
        get
        {
            if (SelectedTask == null || board == null) return "";
            var count = board.Notes.Count(note => note.From == SelectedTask.Key || note.To == SelectedTask.Key);
            return count == 0 ? "" : $"View peer messages ({count})";
        }
    }

    private bool IsVisibleMessage(TeamNote note) => !FocusMessages || SelectedTask == null
        || note.From == SelectedTask.Key || note.To == SelectedTask.Key;

    private PeerMessage[] MessageRows(bool threaded)
    {
        if (board?.Notes is not { Count: > 0 } notes) return [];
        // Board order is causal. Link a reply only to a previous message from
        // the reverse assignment pair. Reusing a role never merges attempts.
        var seen = new Dictionary<string, (TeamNote Note, string Root)>(StringComparer.Ordinal);
        List<(string Root, PeerMessage Row)> rows = [];
        foreach (var note in notes)
        {
            var root = note.Id;
            TeamNote? parentNote = null;
            if (note.ReplyTo != null && seen.TryGetValue(note.ReplyTo, out var prior) &&
                prior.Note.From == note.To && prior.Note.To == note.From &&
                prior.Note.SenderRunId == note.RecipientRunId && prior.Note.RecipientRunId == note.SenderRunId)
            {
                root = prior.Root;
                parentNote = prior.Note;
            }
            seen[note.Id] = (note, root);
            if (!threaded || IsVisibleMessage(note)) rows.Add((root, DescribeNote(note, parentNote)));
        }
        var ordered = threaded ? rows.GroupBy(row => row.Root).SelectMany(group => group) : rows;
        return ordered.Select(item => item.Row).ToArray();
    }

    private PeerMessage DescribeNote(TeamNote note, TeamNote? original)
    {
        var sender = NoteAttempt(note.From, note.SenderRunId);
        var recipient = NoteAttempt(note.To, note.RecipientRunId);
        var delivery = note.DeliveredAt is { } at ? $"Retrieved {at.LocalDateTime:G}" : RetrievalStatus(recipient);
        var kind = string.IsNullOrWhiteSpace(note.Kind) ? "" : TeamLabels.MessageKind(note.Kind) + " · ";
        if (note.AcknowledgedAt is { } acknowledged) delivery += $" · Acknowledged {acknowledged.LocalDateTime:G}";
        else if (note.DeliveredAt != null && Coordination) delivery += " · No acknowledgment";
        return new($"{kind}{NoteSource(note.From, sender)} → {NoteSource(note.To, recipient)}",
            $"Queued {note.CreatedAt.LocalDateTime:G}  ·  {delivery}", note.Text, ReplyContext(note, original), sender, recipient);
    }

    // A task may already have a new worker. Never infer a message recipient from the latest assignment.
    private TeamAttempt? NoteAttempt(string key, string? runId)
    {
        if (string.IsNullOrWhiteSpace(runId)) return null;
        var matches = Tasks.Where(task => task.Key == key).SelectMany(task => task.Attempts)
            .Where(attempt => attempt.ChildRunId == runId).Take(2).ToArray();
        return matches is [var match] ? match : null;
    }

    private string NoteSource(string key, TeamAttempt? attempt)
    {
        if (attempt != null) return $"{key} · Attempt {attempt.Attempt:N0}";
        return Tasks.FirstOrDefault(task => task.Key == key) is { } task ? $"{RoleNameFor(task.Role)} ({key})" : key;
    }

    private string RetrievalStatus(TeamAttempt? recipient)
    {
        if (board != null && TeamLabels.IsClosed(board.Status)) return "Unretrieved";
        return recipient switch
        {
            null => "Retrieval unknown",
            { CompletedAt: not null } or { Status: "completed" or "failed" or "cancelled" } => "Unretrieved",
            _ => "Pending retrieval",
        };
    }

    private string WorkerName(string id) => Workers.FirstOrDefault(worker => worker.Id == id)?.DisplayName ?? id;

    public async Task InitializeAsync(string? parentId)
    {
        try
        {
            var capabilities = await client.GetCapabilitiesAsync(lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            messagingAvailable = capabilities?.Messaging == true;
            limits = capabilities?.Limits;
            Coordination = capabilities?.CoordinationVersion >= 1;
            modernDeployment = capabilities?.CoordinationVersion >= 2;
            if (assistants != null) Assistants = TeamAssistantOption.From(await assistants.GetAssistantsAsync().WaitAsync(lifetime.Token));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error)
        {
            Notice = error.Message;
        }
        if (lifetime.IsCancellationRequested || Parents.Count == 0) return;
        Parent = Parents.FirstOrDefault(item => item.Id == parentId) ?? Parents[0];
        await parentRefresh;
    }

    [RelayCommand]
    public Task RefreshAsync() => ExecuteAsync((id, token) => ReadAsync(id, token));

    // Scheduled reads never disable the editor or swallow a click. A user action supersedes
    // the in-flight read, including any pending page of events.
    public async Task PollAsync(CancellationToken token)
    {
        if (Busy || polling != null || Parent == null || lifetime.IsCancellationRequested) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, token);
        polling = source;
        try
        {
            await ReadAsync(Parent.Id, source.Token);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            // Ending the watch cancels the pending poll.
        }
        catch (Exception error)
        {
            if (!source.IsCancellationRequested) Notice = error.Message;
        }
        finally
        {
            polling = null;
        }
    }

    private async Task ReadAsync(string id, CancellationToken token, string? select = null)
    {
        try
        {
            var current = await client.GetBoardAsync(id, token);
            token.ThrowIfCancellationRequested();
            if (id != Parent?.Id || current.RootRunId != id) throw new InvalidDataException("Team ownership changed.");
            if (board?.Revision > current.Revision) return;
            if (select != null || BoardChanged(current))
                ShowBoard(current, select ?? SelectedTask?.Key);
            if (cursor < current.Sequence) await EventsAsync(id, token);
            OnPropertyChanged(nameof(Approvals));
            OnPropertyChanged(nameof(NeedsApproval));
            OnPropertyChanged(nameof(NoReviews));
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.NotFound && board == null && Parent is { HasBoard: false })
        {
            // A team-enabled parent may answer directly without ever creating a board.
        }
    }

    private bool BoardChanged(TeamBoard current)
    {
        if (board?.Revision != current.Revision || board.Sequence != current.Sequence || board.Status != current.Status ||
            board.Knowledge?.Count != current.Knowledge?.Count || board.Artifacts?.Count != current.Artifacts?.Count || !board.Notes.SequenceEqual(current.Notes))
            return true;

        return current.Tasks.Where(task => task.State == "assigned").Any(task =>
        {
            var previous = Latest(Tasks.FirstOrDefault(item => item.Key == task.Key));
            var latest = Latest(task);
            return previous?.ChildRunId != latest?.ChildRunId || previous?.Attempt != latest?.Attempt
                || previous?.Status != latest?.Status || previous?.CompletedAt != latest?.CompletedAt
                || previous?.Model != latest?.Model || previous?.FallbackReason != latest?.FallbackReason;
        });
    }

    [RelayCommand]
    private Task LoadEventsAsync() => ExecuteAsync(EventsAsync);

    private async Task EventsAsync(string id, CancellationToken token)
    {
        var page = await client.GetEventsAsync(id, cursor, 50, token);
        token.ThrowIfCancellationRequested();
        if (Parent?.Id != id) return;
        foreach (var item in page.Items.Where(item => item.Sequence > cursor))
        {
            // Historical events can predate attempt references. Never link those events to the latest child.
            var target = item.ChildRunId == null ? null : Tasks.Where(task => item.TaskKey == null || task.Key == item.TaskKey)
                .SelectMany(task => task.Attempts).FirstOrDefault(attempt => attempt.ChildRunId == item.ChildRunId
                    && (item.Attempt == null || attempt.Attempt == item.Attempt));
            var title = TeamLabels.Activity(item.Kind);
            if (!string.IsNullOrWhiteSpace(item.TaskKey)) title += $" · {item.TaskKey}";
            var details = $"{TeamLabels.Actor(item.Actor)} · {item.CreatedAt.LocalDateTime:g}";
            Events.Insert(0, new(title, details, item.Reason, target));
            cursor = item.Sequence;
        }
        MoreEvents = page.NextCursor != null;
    }

    private static bool SameReview(TeamTask? previous, TeamTask? current)
    {
        if (previous == null || current == null || previous.Key != current.Key ||
            previous.Revision != current.Revision || previous.State != current.State)
            return false;

        var before = Latest(previous);
        var after = Latest(current);
        return before?.ChildRunId == after?.ChildRunId && before?.Attempt == after?.Attempt;
    }

    private void ShowBoard(TeamBoard? current, string? select)
    {
        var previous = SelectedTask;
        var draft = (Reason, Finding, RevisedInstructions, SummaryFinding);
        var otherFindings = AdditionalFindings.ToArray();
        var included = Evidence.Where(item => item.Include).Select(item => item.Source).ToHashSet();
        var changeStrategy = board == null || board.Strategy != current?.Strategy;
        board = current;
        Rules.SupportsSharedReads = SupportsSharedReads;
        if (changeStrategy) Strategy = TeamStrategy.From(board?.Strategy);
        if (current != null) Objective = current.Objective;
        Tasks = current?.Tasks ?? [];
        SelectedTask = Tasks.FirstOrDefault(item => item.Key == select) ?? (Tasks.Count > 0 ? Tasks[0] : null);
        if (SameReview(previous, SelectedTask))
        {
            (Reason, Finding, RevisedInstructions, SummaryFinding) = draft;
            AdditionalFindings.Clear();
            foreach (var item in otherFindings) AdditionalFindings.Add(item);
            foreach (var item in Evidence) item.Include = included.Contains(item.Source);
        }
        UpdateOptions();
        foreach (var name in new[] { nameof(AcceptedCount), nameof(Active), nameof(CanPlan), nameof(HasTasks), nameof(Graph), nameof(TaskGroups), nameof(SharedFindings), nameof(HasSharedFindings), nameof(PendingReviews), nameof(NoReviews), nameof(NeedsReview), nameof(Workspace), nameof(NoArtifacts), nameof(Knowledge), nameof(HasKnowledge), nameof(StrategyHint),
            nameof(CanChangeStrategy), nameof(Summary), nameof(Roles), nameof(Notes) })
            OnPropertyChanged(name);
        NotifySelection();
    }

    private void NotifySelection()
    {
        foreach (var name in new[] { nameof(TaskSummary), nameof(Links), nameof(Dependents), nameof(HasLinks), nameof(HasDependents),
            nameof(NotePolicy), nameof(Conversations), nameof(FocusLabel), nameof(NoNotes), nameof(Requirements), nameof(MessageLink), nameof(AssignmentHint), nameof(EvidenceSummary), nameof(CanAssign), nameof(CanStop),
            nameof(CanAccept), nameof(SummaryHeader), nameof(CanDecide), nameof(CanRevise), nameof(CanEdit) })
            OnPropertyChanged(name);
    }

    [RelayCommand]
    private Task AssignAsync() => ExecuteAsync(async (id, token) =>
    {
        if (!CanAssign || SelectedTask is not { } task) return;
        var role = board!.Roles.Single(item => item.Key == task.Role);
        if (Evidence.Count(item => item.Include) > 8) throw new InvalidOperationException("Choose up to eight findings.");
        var assignment = new TeamAssignment(task.Revision, role.BindingRevision ?? 1,
            Evidence.Where(item => item.Include).Select(item => item.Source).ToArray());
        await SendAsync(id, task.Key, "assignment", assignment,
            (request, ct) => client.AssignAsync(id, task.Key, assignment, request, ct), token);
        await ReadAsync(id, token, task.Key);
    });

    [RelayCommand]
    private Task StopAsync() => ExecuteAsync(async (id, token) =>
    {
        if (!CanStop || LatestAttempt is not { } attempt) return;
        await subagents.StopAsync(attempt.ChildRunId, token);
        await ReadAsync(id, token);
    });

    [RelayCommand]
    private Task DecideAsync(string? decision) => ExecuteAsync(async (id, token) =>
    {
        if (!CanDecide || SelectedTask is not { } task || decision == null) return;
        if (decision == "revise" && !CanRevise || decision == "accept" && !CanAccept) return;
        var input = ReadDecision(task, decision);
        await SendAsync(id, task.Key, "decision", input,
            (request, ct) => client.DecideAsync(id, task.Key, input, request, ct), token);
        await ReadAsync(id, token, task.Key);
    });

    private TeamDecision ReadDecision(TeamTask task, string decision)
    {
        if (decision == "revise" && string.IsNullOrWhiteSpace(RevisedInstructions))
            throw new InvalidOperationException("Describe what the worker should revise.");
        if (string.IsNullOrWhiteSpace(Reason)) throw new InvalidOperationException("Enter a reason for this decision.");
        var attempt = Latest(task);
        return new TeamDecision(task.Revision, decision, Reason.Trim(), attempt?.Attempt, attempt?.ChildRunId,
            decision == "accept" ? ReadFindings() : null,
            decision == "revise" ? RevisedInstructions.Trim() : null);
    }

    [RelayCommand]
    private Task RetryAsync() => ExecuteAsync(async (id, token) =>
    {
        if (Unconfirmed is not { } original) return;
        await SubmitAsync(original, token);
        await ReadAsync(id, token);
    });

    private Task SendAsync(string id, string key, string action, object body, Func<string, CancellationToken, Task> send,
        CancellationToken token)
    {
        var signature = JsonSerializer.Serialize(new { id, key, action, body }, GaiaJson.Options);
        var original = pending.FirstOrDefault(item => item.Signature == signature);
        return SubmitAsync(original ?? new(id, key, action, signature, Guid.NewGuid().ToString(), send), token);
    }

    private async Task SubmitAsync(PendingMutation operation, CancellationToken token)
    {
        pending.Remove(operation);
        Notice = "";
        try
        {
            await operation.Send(operation.Key, token);
        }
        catch (Exception error) when (!token.IsCancellationRequested && (error is HttpRequestException or TaskCanceledException
            or JsonException || error is GaiaApiException api && (api.Uncertain == true || (int)api.StatusCode >= 500)))
        {
            // Keep the original parent, observed attempt, payload and key even if task selection changes.
            pending.Add(operation);
            throw new InvalidOperationException("Could not confirm the change. Refresh the plan or retry the original request.", error);
        }
        finally
        {
            OnPropertyChanged(nameof(RetryLabel));
        }
    }

    private async Task ExecuteAsync(Func<string, CancellationToken, Task> operation)
    {
        if (Busy || Parent == null || lifetime.IsCancellationRequested) return;
        var id = Parent.Id;
        var token = lifetime.Token;
        Busy = true;
        try
        {
            if (polling is { } scheduled) await scheduled.CancelAsync();
            token.ThrowIfCancellationRequested();
            await operation(id, token);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict ||
            error.Code is "team_resource_busy" or "team_resource_lost")
        {
            Notice = error.Code switch
            {
                "team_resource_busy" => "Another task is using a required resource. Wait for it to finish before assigning this task.",
                "team_resource_lost" => "The resource reservation expired. Review the worker’s progress before assigning it again.",
                _ => "This plan changed. Check the latest task and attempt before trying again."
            };
            try { await ReadAsync(id, token); }
            catch (Exception refreshError) { Notice = refreshError.Message; }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // Closing the board cancels the operation.
        }
        catch (Exception error)
        {
            Notice = error.Message;
        }
        finally
        {
            Busy = false;
        }
    }

    public void Dispose()
    {
        pending.Clear();
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
