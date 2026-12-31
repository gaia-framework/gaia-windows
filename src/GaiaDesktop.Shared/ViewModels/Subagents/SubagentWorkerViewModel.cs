using System.Text.RegularExpressions;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed class SubagentWorkerViewModel : ObservableObject, IDisposable
{
    private const string ClosedStatus = "closed";
    private const string ClosingStatus = "closing";
    private const string PendingStatus = "pending";
    private const string WorkingLabel = "Working";

    private readonly ISubagentsService _service;
    private readonly IChatMessageViewModelFactory _messageFactory;
    private readonly IDispatcherService _dispatcher;
    private readonly IWindowsClipboardService _clipboard;
    private readonly Func<IEnumerable<MessageContentItem>, Task>? _prepareMedia;
    private readonly Action<IEnumerable<ChatMessageViewModel>>? _configureMessages;
    private readonly SubagentTranscriptReconciler _transcript = new();
    private string? _recoveredRunId;
    private int _recoveredSequence;
    private string? _recoveredStatus;
    private string? _recoveredStatusDetail;
    private string? _recoveredPendingApprovalId;
    private (string RunId, string RequestId, string Status, IReadOnlyList<MessageContentItem> Tools)? _acknowledgedApproval;
    private string _fallbackTask = "";
    private string? _canonicalAssignment;
    private string? _name;
    private string _latestVisibleUpdate = "";
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _watch;
    private SubagentDto _worker;
    private string _followUpText = "";
    private bool _busy;
    private bool _expanded;
    private string _error = "";
    private string _status = "";
    private long _requestRevision;
    private bool _disposed;
    private bool _detailInvalidated;
    private string? _inspectionParentRunId;
    private IReadOnlyDictionary<string, SubagentParentTask> _parentTasks = new Dictionary<string, SubagentParentTask>();

    public SubagentWorkerViewModel(SubagentDto worker, ISubagentsService service, IChatMessageViewModelFactory messageFactory,
        IDispatcherService dispatcher, IWindowsClipboardService clipboard,
        Func<IEnumerable<MessageContentItem>, Task>? prepareMedia = null,
        Action<IEnumerable<ChatMessageViewModel>>? configureMessages = null)
    {
        _worker = worker; _service = service; _messageFactory = messageFactory; _dispatcher = dispatcher; _clipboard = clipboard;
        _prepareMedia = prepareMedia; _configureMessages = configureMessages;
        if (service.GetPendingFollowUp(worker.Id) is { } pending)
        { _followUpText = pending.Text; }

        RefreshCommand = new AsyncRelayCommand(() => ExecuteAsync(() => Task.CompletedTask), () => !IsBusy);
        FollowUpCommand = new AsyncRelayCommand(() => ExecuteAsync(FollowUpAsync), () => CanFollowUp);
        StopCommand = new AsyncRelayCommand(() => ExecuteAsync(StopCurrentWorkAsync), () => !IsBusy && CanControlWorker && !string.IsNullOrEmpty(_worker.CurrentRunId));
        CloseCommand = new AsyncRelayCommand(() => ExecuteAsync(CloseWorkerAsync), () => !IsBusy && CanCloseWorker);
        Update(worker);
    }

    public string Id => _worker.Id;
    public string? CurrentRunId => _worker.CurrentRunId;
    public long ResourceRevision => _worker.Revision;
    public bool NeedsDetailRefresh => _detailInvalidated;
    public DateTimeOffset? LastActivityAt => _worker.LastActivityAt;
    public string FullAssignment
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_canonicalAssignment))
                return _canonicalAssignment;

            if (!string.IsNullOrWhiteSpace(_fallbackTask))
                return _fallbackTask;

            return _worker.Task ?? "";
        }
    }
    public string TaskTitle => TaskPreview(FullAssignment) is { Length: > 0 } title ? title : "Delegated task";
    public string DisplayName => _name ?? TaskTitle;
    public string CurrentTask => !string.IsNullOrWhiteSpace(_worker.Task) ? _worker.Task : FullAssignment;
    public string CurrentTaskSummary => TaskPreview(CurrentTask);
    public bool HasCurrentTaskSummary => !string.IsNullOrWhiteSpace(CurrentTaskSummary)
        && !string.Equals(DisplayName, CurrentTaskSummary, StringComparison.Ordinal);
    public string AccessibilityLabel => HasCurrentTaskSummary
        ? $"{DisplayName}. Task: {CurrentTaskSummary}. {StatusLabel}" : $"{DisplayName}. {StatusLabel}";
    public bool HasCurrentWork => CanAcceptInstructions && CanControlWorker && !string.IsNullOrWhiteSpace(_worker.CurrentRunId);
    public bool CanActOnParent => _activeParentRunId != null && (_inspectionParentRunId == null || _inspectionParentRunId == _activeParentRunId);
    private bool CanControlWorker => _inspectionParentRunId == null || CanActOnParent;
    public bool CanCloseWorker => _worker.State == "open" && CanControlWorker;
    public string InspectionTitle { get; } = "Subagent history";
    public string AssignmentHistoryNotice => $"{Runs.Count} assignment{(Runs.Count == 1 ? "" : "s")} shown";
    public string TaskStatusLabel => _inspectionParentRunId == null || _inspectionParentRunId == _activeParentRunId
        ? StatusLabel : Runs.FirstOrDefault(run => run.ParentRunId == _inspectionParentRunId)?.StatusLabel ?? "Assignment history";
    public string RetentionNotice
    {
        get
        {
            if (_worker.State == "open")
            {
                if (StatusLabel is "Completed" or "Ready" or "Stopped" or "Needs attention")
                    return "Retained in this conversation and available for another assignment.";

                return "Reusable in this conversation after the current assignment.";
            }

            return "";
        }
    }
    public string AvailabilityLabel => _worker.State switch
    {
        ClosedStatus => "Closed to new assignments", ClosingStatus => "Closing to new assignments",
        _ => "Retained in this conversation",
    };
    public string ReadOnlyNotice => _worker.State switch
    {
        ClosedStatus => "This subagent is closed. Its assignment, context and run history remain available.",
        ClosingStatus => "This subagent is closing. Its assignment, context and run history remain available.",
        _ when _inspectionParentRunId != null && !CanActOnParent => "This task's history is read-only. Open the conversation overview to work with the current parent task.",
        _ when _service.GetPendingFollowUp(Id) != null => "Retry the pending instruction to recover its admission status.",
        _ when _activeParentRunId == null => "Retained for the next task. Start a delegated parent task to send another instruction.",
        _ => "",
    };
    public string LatestUpdateHeading { get; } = "Latest activity";
    public string RetainedInstruction => CanAcceptInstructions ? "" : FollowUpText;
    public string ProviderLabel => Model.Split('/')[0].ToLowerInvariant() switch
    {
        "openai" => "OpenAI", "azure" => "Azure", "anthropic" => "Anthropic", "google" => "Google",
        "groq" => "Groq", "meta" => "Meta", "subagent-fixture" => "Fixture",
        _ => Model.Contains('/') ? Model.Split('/')[0] : Model,
    };
    public string ProviderModelLabel => Model.Contains('/') ? $"{ProviderLabel} · {Model[(Model.IndexOf('/') + 1)..]}" : Model;
    public string StatusLabel => _worker.State switch
    {
        ClosedStatus => "Closed",
        ClosingStatus => "Closing",
        _ => GetRunStatusLabel(),
    };

    private string GetRunStatusLabel()
    {
        var current = !string.IsNullOrWhiteSpace(_worker.CurrentRunId);
        var runId = current ? _worker.CurrentRunId : _worker.LatestRunId;
        var (status, detail) = GetRunStatus(runId, current);

        return status switch
        {
            "completed" => "Completed",
            "cancelled" => "Stopped",
            "failed" => "Needs attention",
            _ when detail == "queued_subagent" || status == "queued" => "Queued",
            _ when !current => "Ready",
            _ => GetCurrentWorkLabel(runId, detail),
        };
    }

    private (string? Status, string? Detail) GetRunStatus(string? runId, bool current)
    {
        // Recovery is newer than the overview. Its null detail clears a previous approval wait.
        if (_recoveredRunId == runId && _recoveredStatus != null)
            return (_recoveredStatus, _recoveredStatusDetail);

        return current
            ? (_worker.CurrentRunStatus, _worker.CurrentRunStatusDetail)
            : (_worker.LatestRunStatus, _worker.LatestRunStatusDetail);
    }

    private string GetCurrentWorkLabel(string? runId, string? detail) => detail switch
    {
        "waiting_for_approval" when _acknowledgedApproval is { } acknowledged
            && acknowledged.RunId == runId && acknowledged.RequestId == _recoveredPendingApprovalId => "Confirming decision",
        "waiting_for_approval" => "Needs approval",
        "waiting_for_subagents" => "Waiting",
        "waiting_for_budget" => "Paused for budget",
        "waiting_for_recovery" => "Paused for recovery",
        _ => WorkingLabel,
    };

    public bool IsWorking => StatusLabel == WorkingLabel;
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public string LatestVisibleUpdate => Preview(InlinePreview(_worker.LatestUpdate ?? _latestVisibleUpdate), 180) is { Length: > 0 } update ? update : StatusLabel switch
    {
        "Needs approval" => "Waiting for your decision", "Confirming decision" => "Decision recorded; waiting for Run updates",
        WorkingLabel => "Working on the assignment", "Queued" => "Waiting for a worker slot",
        "Waiting" => "Waiting for delegated work", "Completed" => "The latest assignment completed", "Stopped" => "The latest assignment stopped",
        "Closed" => "Task closed", "Closing" => "Finishing active work", "Needs attention" => "The last turn failed", _ => "Ready for an assignment",
    };
    public string ElapsedText
    {
        get
        {
            var timestamp = _worker.LastActivityAt ?? (_worker.CreatedAt == default ? (DateTimeOffset?)null : _worker.CreatedAt);
            if (timestamp.HasValue)
                return $"{(_worker.LastActivityAt.HasValue ? "Last active" : "Created")} {timestamp.Value.LocalDateTime:g}";

            return "";
        }
    }
    private static string Preview(string text, int limit)
    {
        if (string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is { } normalized)
        {
            if (normalized.Length > limit)
                return normalized[..(limit - 1)] + "…";

            return normalized;
        }

        return "";
    }

    private static string InlinePreview(string text)
    {
        var preview = text.Length > 2048 ? text[..2048] : text;
        var timeout = TimeSpan.FromMilliseconds(250);
        try
        {
            preview = Regex.Replace(preview, @"^#{1,6}\s+", "", RegexOptions.Multiline, timeout);
            preview = Regex.Replace(preview, @"!?\[([^\]]+)\]\([^\r\n)]+\)", "$1", RegexOptions.None, timeout);
            preview = Regex.Replace(preview, @"\*\*([^*]+)\*\*", "$1", RegexOptions.None, timeout);
            preview = Regex.Replace(preview, @"__([^_]+)__", "$1", RegexOptions.None, timeout);
            preview = Regex.Replace(preview, @"(`+)([^`]+)\1", "$2", RegexOptions.None, timeout);
        }
        catch (RegexMatchTimeoutException)
        {
            // Formatting is optional. Keep the bounded preview and any completed replacements.
        }

        return preview;
    }
    private static string TaskPreview(string text)
    {
        var normalized = Preview(text, int.MaxValue);
        for (var index = 0; index < normalized.Length - 1; index++)
            if (normalized[index] is '.' or '!' or '?' && char.IsWhiteSpace(normalized[index + 1]))
                return Preview(normalized[..(index + 1)], 104);
        return Preview(normalized, 104);
    }

    public string Model => _worker.Model ?? "";
    public string Instructions => _worker.Instructions ?? "";
    public string SharedContextDescription => _worker.SharedContext == "assignment" ? "Shared context: the assignment and this worker’s own conversation." : "";
    public string Label => $"{DisplayName} - {_worker.State}{(string.IsNullOrEmpty(_worker.CurrentRunId) ? "" : " - turn active")}";
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string Error { get => _error; private set { SetProperty(ref _error, value); OnPropertyChanged(nameof(HasError)); } }
    public bool IsBusy { get => _busy; private set { SetProperty(ref _busy, value); NotifyCommands(); } }
    public bool IsExpanded
    {
        get => _expanded;
        set { if (SetProperty(ref _expanded, value)) { if (value) RefreshCommand.Execute(null); else StopWatch(); } }
    }
    public string FollowUpText { get => _followUpText; set { SetProperty(ref _followUpText, value); OnPropertyChanged(nameof(RetainedInstruction)); NotifyCommands(); } }
    public bool CanAcceptInstructions => !_disposed && _worker.State == "open";
    private string? _activeParentRunId;
    public void SetActiveParent(string? parentRunId)
    {
        _activeParentRunId = parentRunId;
        NotifyCommands(); NotifySummary();
    }
    public void SetInspectionParent(string? parentRunId)
    {
        if (_inspectionParentRunId == parentRunId) return;
        _inspectionParentRunId = parentRunId;
        if (parentRunId != null)
            foreach (var report in Reports.Where(report => report.ParentRunId != parentRunId).ToList()) Reports.Remove(report);
        Interlocked.Increment(ref _requestRevision);
        _detailInvalidated = true;
        NotifyCommands(); NotifySummary();
    }
    public void SetParentTasks(IReadOnlyDictionary<string, SubagentParentTask> parents)
    {
        if (_parentTasks.Count == parents.Count && _parentTasks.All(pair => parents.GetValueOrDefault(pair.Key) == pair.Value)) return;
        _parentTasks = parents;
        _detailInvalidated = true;
        OnPropertyChanged(nameof(InspectionTitle));
    }
    public bool CanFollowUp => !IsBusy && CanAcceptInstructions && !string.IsNullOrWhiteSpace(FollowUpText)
        && (CanActOnParent || _service.GetPendingFollowUp(Id) is { } pending && pending.Text == FollowUpText.Trim()
            && (_inspectionParentRunId == null || pending.ParentRunId == _inspectionParentRunId));
    private IReadOnlyList<RunDto> _chatRuns = [];
    private string? _selectedAssignmentId;
    public string? SelectedAssignmentId => _selectedAssignmentId;
    public bool IsAllActivity => _selectedAssignmentId == null;
    public ObservableCollection<SubagentChatEntry> ActivityMessages { get; } = [];
    public void SelectAssignment(string? id)
    {
        _selectedAssignmentId = id;
        RefreshActivityMessages();
        OnPropertyChanged(nameof(SelectedAssignmentId)); OnPropertyChanged(nameof(IsAllActivity));
    }
    private void RefreshActivityMessages()
    {
        SubagentTranscriptReconciler.Reconcile(ActivityMessages, SubagentChatHistory.Entries(Messages, _chatRuns, _selectedAssignmentId));
        OnPropertyChanged(nameof(UnlinkedReports));
    }
    public IEnumerable<SubagentProgressReportDto> UnlinkedReports => (_worker.Reports ?? []).DistinctBy(report => report.Id).Where(report => report.SubagentId == Id
        && (_selectedAssignmentId == null || report.ChildRunId == _selectedAssignmentId)
        && _chatRuns.Any(run => run.Id == report.ChildRunId && run.ParentRunId == report.ParentRunId && run.ConversationId == _worker.ConversationId)
        && !ActivityMessages.Any(entry => entry.Message.Content.Any(part => part.ContentItemId == "subagent-progress:" + report.Id)));
    public ObservableCollection<SubagentProgressReportDto> Reports { get; } = [];
    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];
    public ObservableCollection<SubagentRunHistoryItem> Runs { get; } = [];
    public IAsyncRelayCommand RefreshCommand { get; }
    public IAsyncRelayCommand FollowUpCommand { get; }
    public IAsyncRelayCommand StopCommand { get; }
    public IAsyncRelayCommand CloseCommand { get; }

    private bool IsOlder(SubagentDto worker) => worker.Revision < _worker.Revision
        || (worker.Revision == _worker.Revision && worker.LastActivityAt.HasValue && _worker.LastActivityAt.HasValue
            && worker.LastActivityAt < _worker.LastActivityAt)
        || (worker.Revision == _worker.Revision && worker.LastActivityAt == _worker.LastActivityAt
            && (worker.UpdatedAt < _worker.UpdatedAt || worker.UpdatedAt == _worker.UpdatedAt
                && (_worker.State == ClosedStatus && worker.State != ClosedStatus || _worker.State == ClosingStatus && worker.State == "open")));

    public void Update(SubagentDto worker)
    {
        if (worker.Id != Id || IsOlder(worker)) return;
        if (worker.Revision != _worker.Revision || worker.LastActivityAt != _worker.LastActivityAt
            || worker.State != _worker.State || worker.CurrentRunId != _worker.CurrentRunId || worker.LatestRunId != _worker.LatestRunId
            || worker.CurrentRunStatus != _worker.CurrentRunStatus || worker.LatestRunStatus != _worker.LatestRunStatus
            || worker.CurrentRunStatusDetail != _worker.CurrentRunStatusDetail || worker.LatestRunStatusDetail != _worker.LatestRunStatusDetail)
        {
            Interlocked.Increment(ref _requestRevision);
            _detailInvalidated = true;
            _recoveredStatus = null;
            _recoveredStatusDetail = null;
        }
        if (_worker.CurrentRunId != worker.CurrentRunId) StopWatch();
        _canonicalAssignment = worker.Assignment ?? _canonicalAssignment;
        if (!string.IsNullOrWhiteSpace(worker.Name)) _name = worker.Name.Trim();
        if (worker.Reports != null)
        {
            var reports = worker.Reports.Where(report => report.SubagentId == Id
                && (_inspectionParentRunId == null || report.ParentRunId == _inspectionParentRunId)).DistinctBy(report => report.Id)
                .OrderBy(report => report.CreatedAt).ThenBy(report => report.ChildRunId, StringComparer.Ordinal)
                .ThenBy(report => report.Sequence).ThenBy(report => report.Id, StringComparer.Ordinal)
                .Select(report => Reports.FirstOrDefault(existing => existing.Id == report.Id) ?? report).ToList();
            SubagentTranscriptReconciler.Reconcile(Reports, reports);
        }
        _worker = worker;
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Model)); OnPropertyChanged(nameof(Instructions)); OnPropertyChanged(nameof(SharedContextDescription));
        NotifyCommands();
        NotifySummary();
    }

    public async Task RefreshAsync(bool watch = true)
    {
        var revision = Interlocked.Increment(ref _requestRevision);
        var detail = await _service.GetDetailAsync(Id, _lifetime.Token);
        if (_disposed || revision != _requestRevision || IsOlder(detail.Worker)) return;
        if (_prepareMedia != null)
        {
            var content = detail.Messages.SelectMany(message => message.Content)
                .Concat(detail.Recovery?.PartialMessage?.ContentItems ?? [])
                .SelectMany(item => new[] { item }.Concat(item.ToolImages));
            await _prepareMedia(content);
        }
        await _dispatcher.RunOnUIThreadAsync(() =>
        {
            if (_disposed || revision != _requestRevision || IsOlder(detail.Worker)) return;
            if (detail.Recovery is { } snapshot && snapshot.RunId == _recoveredRunId && snapshot.LatestSequence < _recoveredSequence) return;
            UpdateWorkerSummary(detail);
            ApplyWorkerHistory(detail);
            Error = "";
            UpdateWatch(detail, watch);
        });
    }

    private void ApplyWorkerHistory(SubagentDetail detail)
    {
        var history = detail.Runs.Where(run => run.ConversationId == detail.Worker.ConversationId
            && (run.SubagentId == null || run.SubagentId == Id)).ToList();
        var historyIds = history.Where(run => run.ParentRunId == _inspectionParentRunId).Select(run => run.Id).ToHashSet();
        var scoped = detail;
        if (_inspectionParentRunId != null)
        {
            scoped = detail with
            {
                Runs = history,
                Recovery = detail.Recovery != null && historyIds.Contains(detail.Recovery.RunId) ? detail.Recovery : null,
            };
        }
        // Message endpoints alone cannot identify every tool/intermediate message in a task.
        // Keep the complete worker transcript, and scope assignment history/approval controls separately.
        _transcript.Apply(Messages, detail, _messageFactory, _configureMessages);
        ApplyAcknowledgedToolStatus();
        ReconcileApproval(scoped);
        SubagentTranscriptReconciler.Reconcile(Runs, history.OrderByDescending(run => run.CreatedTimestamp)
            .Select(run => SubagentRunHistoryItem.Create(run, detail.Messages, _parentTasks, _inspectionParentRunId)).ToList());
        _chatRuns = history;
        RefreshActivityMessages();
        OnPropertyChanged(nameof(AssignmentHistoryNotice));
        OnPropertyChanged(nameof(TaskStatusLabel));
    }

    private void UpdateWatch(SubagentDetail detail, bool watch)
    {
        if (detail.Recovery?.PendingApproval is { Status: PendingStatus } && !IsAcknowledged(detail.Recovery)) StopWatch();
        else if (watch && IsExpanded && detail.Worker.CurrentRunId != null && detail.Recovery != null) StartWatch(detail.Recovery);
    }

    private void UpdateWorkerSummary(SubagentDetail detail)
    {
        Update(detail.Worker);
        _detailInvalidated = false;
        if (detail.Recovery is { } recovery)
        {
            _recoveredRunId = recovery.RunId;
            _recoveredSequence = recovery.LatestSequence;
            _recoveredStatus = recovery.Status;
            _recoveredPendingApprovalId = recovery.PendingApproval is { Status: PendingStatus } approval ? approval.ApprovalRequestId : null;
            _recoveredStatusDetail = recovery.StatusDetail == "waiting_for_approval" && _recoveredPendingApprovalId == null ? null : recovery.StatusDetail;
        }
        Status = detail.Recovery?.StatusDetail ?? detail.Recovery?.Status ?? detail.Worker.State;
        var assignment = string.Join("\n\n", detail.Messages.FirstOrDefault(message => message.Role == "user")?.Content.Where(item => item.Type == "text").Select(item => item.Text).Where(text => !string.IsNullOrWhiteSpace(text)) ?? []);
        if (!string.IsNullOrWhiteSpace(assignment)) _fallbackTask = assignment;
        var partialText = detail.Recovery?.PartialMessage?.ContentItems?.LastOrDefault(item => item.Type is "text" or "intermediate_text")?.Text;
        var savedText = detail.Messages.LastOrDefault(message => message.Role == "assistant")?.Content.LastOrDefault(item => item.Type is "text" or "intermediate_text")?.Text;
        _latestVisibleUpdate = partialText ?? savedText ?? "";
        if (detail.Recovery?.PendingApproval is { Status: PendingStatus } pending && !IsAcknowledged(detail.Recovery))
            _latestVisibleUpdate = pending.GatedToolCalls.FirstOrDefault()?.Summary ?? "Waiting for your decision";
        NotifySummary();
    }

    private void ReconcileApproval(SubagentDetail detail)
    {
        var recovery = detail.Recovery;
        var approval = recovery?.PendingApproval;
        var existing = Messages.OfType<ToolApprovalMessageViewModel>().ToList();
        foreach (var previous in existing)
            if (approval?.Status != PendingStatus || IsAcknowledged(recovery!) || previous.RunId != recovery!.RunId || previous.Approval.ApprovalRequestId != approval.ApprovalRequestId)
                Messages.Remove(previous);
        if (approval is not { Status: PendingStatus } || IsAcknowledged(recovery!)) return;
        var card = Messages.OfType<ToolApprovalMessageViewModel>().FirstOrDefault();
        if (card != null)
        {
            if (card.NeedsRecovery) card.MarkPendingRecovered();
            return;
        }
        card = new ToolApprovalMessageViewModel(recovery!.RunId, approval, recovery.LatestSequence) { ConversationId = detail.Worker.ConversationId };
        card.ConfigureActions(DecideApprovalAsync, _clipboard.CopyToClipboard, RecoverApprovalAsync);
        Messages.Add(card);
    }

    private bool IsAcknowledged(RunRecoveryResponseDto recovery) => _acknowledgedApproval is { } acknowledged
        && acknowledged.RunId == recovery.RunId && acknowledged.RequestId == recovery.PendingApproval?.ApprovalRequestId;

    private void ApplyAcknowledgedToolStatus()
    {
        if (_acknowledgedApproval is { } acknowledged)
            _transcript.ApplyApprovalDecision(Messages, acknowledged.RunId, acknowledged.Tools, acknowledged.Status);
    }

    private async Task DecideApprovalAsync(ToolApprovalMessageViewModel card, string decision)
    {
        if (!CanControlWorker) { card.MarkDecisionFailed("This task's history is read-only. Open the conversation overview to review current approvals."); return; }
        if (IsBusy || _disposed) { card.MarkDecisionFailed("Another worker operation is in progress. Try again when it finishes."); return; }
        IsBusy = true; Error = "";
        var acknowledged = false;
        var tools = _transcript.CaptureApprovalTools(Messages, card.RunId, card.Approval.ApprovalRequestId);
        try
        {
            await _service.DecideApprovalAsync(card.RunId, card.ConversationId, card.Approval.ApprovalRequestId, decision == "approve", _lifetime.Token);
            acknowledged = true;
            var status = decision == "approve" ? "approved" : "rejected";
            _acknowledgedApproval = (card.RunId, card.Approval.ApprovalRequestId, status, tools);
            card.MarkDecisionRecorded(status);
            ApplyAcknowledgedToolStatus();
            NotifySummary();
            await RefreshAsync();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { card.MarkDecisionFailed("Worker inspection ended."); }
        catch (Exception error)
        {
            if (!_disposed)
            {
                Interlocked.Increment(ref _requestRevision);
                Error = error.Message;
                card.MarkRecoveryRequired(acknowledged ? "Decision recorded. Recover Run updates to continue." : "Decision status is unconfirmed. Recover the Run before retrying.");
            }
        }
        finally { if (!_disposed) IsBusy = false; }
    }

    private async Task RecoverApprovalAsync(ToolApprovalMessageViewModel card)
    {
        if (!card.TryBeginRecovery()) return;
        try { await RefreshAsync(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Closing the worker view stops approval recovery.
        }
        catch (Exception error) { if (!_disposed) { Error = error.Message; card.MarkRecoveryRequired("Run recovery is unavailable. Try again."); } }
        finally { card.EndRecovery(); }
    }

    private async Task StopCurrentWorkAsync()
    {
        if (!CanControlWorker) throw new InvalidOperationException("This task's history is read-only. Open the conversation overview to review current work.");
        var expectedRunId = _worker.CurrentRunId;
        var detail = await _service.GetDetailAsync(Id, _lifetime.Token);
        if (_disposed) return;
        if (detail.Worker.CurrentRunId != expectedRunId)
        {
            await RefreshAsync();
            throw new InvalidOperationException("The worker's current turn changed. Review the updated activity before stopping.");
        }
        if (!string.IsNullOrWhiteSpace(expectedRunId)) await _service.StopAsync(expectedRunId, _lifetime.Token);
    }

    private async Task CloseWorkerAsync()
    {
        if (!CanCloseWorker) throw new InvalidOperationException("This task's history is read-only. Open the conversation overview to close the retained subagent.");
        var closed = await _service.CloseAsync(Id, _lifetime.Token);
        if (_disposed) return;
        if (closed.Id != Id || closed.ParentRunId != _worker.ParentRunId || closed.ConversationId != _worker.ConversationId)
            throw new InvalidOperationException("The close response does not match this worker.");
        Update(closed);
    }

    private async Task FollowUpAsync()
    {
        var submittedDraft = FollowUpText;
        var text = submittedDraft.Trim();
        var pending = _service.GetPendingFollowUp(Id);
        if (pending == null) RequireActiveParent();
        if (pending != null && _inspectionParentRunId != null && pending.ParentRunId != _inspectionParentRunId)
            throw new InvalidOperationException("The pending instruction belongs to a different parent task. Open the conversation overview to retry it.");
        if (pending != null && pending.Text != text)
            throw new InvalidOperationException("Retry the pending instruction before starting another one.");
        if (pending is { ParentRunId: null })
            await _service.FollowUpAsync(Id, pending.Text, pending.Key, _lifetime.Token);
        else
        {
            var parentRunId = pending?.ParentRunId ?? _activeParentRunId;
            if (parentRunId == null) throw new InvalidOperationException("Start a delegated parent task before sending another instruction.");
            await _service.FollowUpForParentAsync(Id, text, pending?.Key ?? Guid.NewGuid().ToString(), parentRunId, _lifetime.Token);
        }
        if (FollowUpText == submittedDraft) FollowUpText = "";
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (IsBusy || _disposed) return;
        IsBusy = true; Error = "";
        try
        {
            await action();
            // A newer overview can invalidate a detail already in flight. Retry once immediately;
            // retain the flag for the next parent poll if the server still returns an older detail.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await RefreshAsync();
                if (!_detailInvalidated) break;
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The worker view was disposed during this request.
        }
        catch (Exception error) { if (!_disposed) Error = error.Message; }
        finally { if (!_disposed) IsBusy = false; }
    }

    private void StartWatch(RunRecoveryResponseDto recovery)
    {
        if (_watch != null) return;
        _watch = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ = WatchAsync(recovery, _watch);
    }

    private async Task WatchAsync(RunRecoveryResponseDto recovery, CancellationTokenSource source)
    {
        try
        {
            await _service.WatchRunAsync(recovery.RunId, recovery.LatestSequence, () => RefreshAsync(false), source.Token);
            if (!source.IsCancellationRequested)
            {
                await RefreshAsync(false);
                await _dispatcher.RunOnUIThreadAsync(() =>
                {
                    if (!_disposed && !source.IsCancellationRequested && ReferenceEquals(_watch, source) && IsExpanded
                        && _worker.CurrentRunId == recovery.RunId && StatusLabel is WorkingLabel or "Queued" or "Waiting" or "Confirming decision")
                        Error = "Activity updates disconnected. Refresh to reconnect.";
                });
            }
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            // Stopping the watch cancels the active subscription.
        }
        catch (Exception error)
        {
            await _dispatcher.RunOnUIThreadAsync(() => { if (!_disposed && !source.IsCancellationRequested && ReferenceEquals(_watch, source) && IsExpanded) Error = $"{error.Message} Refresh to reconnect."; });
        }
        finally
        {
            if (ReferenceEquals(_watch, source))
                _watch = null;

            source.Dispose();
        }
    }

    private void NotifySummary()
    {
        OnPropertyChanged(nameof(CanAcceptInstructions)); OnPropertyChanged(nameof(TaskTitle)); OnPropertyChanged(nameof(ProviderLabel)); OnPropertyChanged(nameof(ProviderModelLabel));
        OnPropertyChanged(nameof(FullAssignment)); OnPropertyChanged(nameof(HasCurrentWork)); OnPropertyChanged(nameof(ReadOnlyNotice)); OnPropertyChanged(nameof(LatestUpdateHeading));
        OnPropertyChanged(nameof(RetainedInstruction));
        OnPropertyChanged(nameof(RetentionNotice));
        OnPropertyChanged(nameof(AvailabilityLabel));
        OnPropertyChanged(nameof(InspectionTitle)); OnPropertyChanged(nameof(TaskStatusLabel)); OnPropertyChanged(nameof(CanActOnParent)); OnPropertyChanged(nameof(CanCloseWorker));
        OnPropertyChanged(nameof(DisplayName)); OnPropertyChanged(nameof(CurrentTask)); OnPropertyChanged(nameof(CurrentTaskSummary)); OnPropertyChanged(nameof(HasCurrentTaskSummary));
        OnPropertyChanged(nameof(AccessibilityLabel)); OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(StatusLabel)); OnPropertyChanged(nameof(IsWorking)); OnPropertyChanged(nameof(ElapsedText)); OnPropertyChanged(nameof(LatestVisibleUpdate));
    }

    private void NotifyCommands()
    {
        OnPropertyChanged(nameof(CanFollowUp));
        OnPropertyChanged(nameof(ReadOnlyNotice));
        RefreshCommand?.NotifyCanExecuteChanged(); FollowUpCommand?.NotifyCanExecuteChanged();
        StopCommand?.NotifyCanExecuteChanged(); CloseCommand?.NotifyCanExecuteChanged();
    }

    private void RequireActiveParent()
    {
        if (!CanActOnParent) throw new InvalidOperationException("This parent task is no longer active. Open the conversation overview for the current task.");
    }

    private void StopWatch() { _watch?.Cancel(); _watch = null; }
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _lifetime.Cancel();
        StopWatch();
        _lifetime.Dispose();
    }
}
