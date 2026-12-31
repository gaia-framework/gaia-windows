using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Voice;
using System.Text.Json;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Voice;

/// <summary>A voice review link is valid only while its task and result are still present.</summary>
public sealed record VoiceDeskReview(VoiceTaskViewModel Task, string ReviewId)
{
    public bool IsCurrent(IEnumerable<VoiceTaskViewModel> tasks) => tasks.Contains(Task)
        && !string.IsNullOrEmpty(ReviewId) && Task.Content.Any(row => row.Item.DeskReviewId == ReviewId);
}

public sealed class VoiceTaskViewModel : ObservableObject
{
    private const string CancelledStatus = "cancelled";
    private const string CompletedStatus = "completed";
    private const string FailedStatus = "failed";
    private const string PendingStatus = "pending";

    private readonly IVoiceSessionDataService data;
    private readonly IDispatcherService dispatcher;
    private RunRecoveryResponseDto? snapshot;
    private readonly string? conversationId;
    private readonly System.Threading.Lock refreshGate = new();
    private Task? refresh;
    private int busy;
    private string? displayName;
    private string status = "queued";
    private string result = "";
    private string error = "";
    private string? contentVersion;
    private string? approvalVersion;
    private long decisionGeneration;
    internal MailScheduleSession? MailSchedules { get; init; }
    private readonly ToolInvocationReconciler toolInvocations = new();

    public ObservableCollection<VoiceApprovalCallViewModel> ApprovalCalls { get; } = new();

    public ObservableCollection<VoiceTaskContentViewModel> Content { get; } = new();

    public string? ResultMessageId { get; private set; }

    public event Action<ChatMessageDto>? MessageUpdated;

    private string? resultVersion;

    public string RunId { get; }
    public VoiceSubagentActivityViewModel? Subagents { get; init; }
    internal void NotifySubagentsChanged()
    { OnPropertyChanged(nameof(NeedsAttention)); OnPropertyChanged(nameof(DisplayStatus)); }

    public int ActivityNumber { get; }

    public string ActivityTitle => ActivityNumber > 0 ? $"{ActivityNumber}. {Title}" : Title;

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public string Result
    {
        get => result;
        private set => SetProperty(ref result, value);
    }

    public string Error
    {
        get => error;
        private set => SetProperty(ref error, value);
    }

    private string answerDraft = "";

    public string AnswerDraft
    {
        get => answerDraft;

        set
        {
            if (SetProperty(ref answerDraft, value))
                AnswerCommand.NotifyCanExecuteChanged();
        }
    }

    public string ClarificationQuestion => snapshot?.VoiceContext?.Question ?? "";

    public bool NeedsClarification => Active && snapshot?.VoiceContext is { IsValid: true };

    public bool AnswerPending => data.GetPendingClarification(RunId) != null;

    public IAsyncRelayCommand AnswerCommand { get; }

    public string ApprovalSummary => snapshot?.PendingApproval?.Summary ?? "";

    public string ApprovalArguments => string.Join("\n", snapshot?.PendingApproval?.GatedToolCalls?.Where(tool => tool != null)
        .Select(tool => $"{tool.ToolName}: {tool.DisplayArguments?.Value.ToString() ?? tool.RequestedPayloadPreview?.ToString() ?? tool.Summary}") ?? []);

    private bool CurrentMailSession => !ApprovalCalls.Any(call => MailTrackingReview.Supports(call.ToolName))
        || MailSchedules?.Current != false;

    public bool PendingApproval => Active && snapshot?.PendingApproval?.Status == PendingStatus
        && CurrentMailSession && data.GetPendingApprovalDecision(RunId) == null;

    public bool CanSubmitApproval => PendingApproval && !NeedsClarification
        && ToolApprovalEnvelopePolicy.Error(snapshot?.PendingApproval) == null && !ApprovalCalls.Any(call => call.ApprovalError != null);

    public bool NeedsAttention => Subagents?.NeedsAttention == true || Active && (snapshot?.PendingApproval?.Status == PendingStatus || NeedsClarification || snapshot?.StatusDetail is "waiting_for_voice_context" or "waiting_for_budget" or "waiting_for_recovery");

    public string Title
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(displayName))
                return displayName;

            if (!string.IsNullOrWhiteSpace(ApprovalSummary))
                return ApprovalSummary;

            return Content.FirstOrDefault(item => item.IsTool)?.Item.ToolDisplayName ?? "Task";
        }
    }

    internal void SetDisplayName(string? value)
    {
        if (displayName == value)
            return;

        displayName = value;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ActivityTitle));
    }

    public string DisplayStatus
    {
        get
        {
            if (NeedsClarification)
                return (snapshot?.PendingApproval?.Status == PendingStatus ? "Needs clarification · Approval pending" : "Needs clarification");

            if (Active && snapshot?.PendingApproval?.Status == PendingStatus)
                return (PendingApproval ? "Needs approval" : "Confirming decision");

            if (Active && snapshot?.StatusDetail == "waiting_for_voice_context")
                return "Needs clarification";

            if (Active && snapshot?.StatusDetail == "waiting_for_budget")
                return "Paused for budget";

            if (Active && snapshot?.StatusDetail == "waiting_for_recovery")
                return "Paused for recovery";

            return Status switch
            {
                CompletedStatus => "Completed",
                CancelledStatus => "Cancelled",
                FailedStatus => "Failed",
                "queued" => "Queued",
                "waiting_for_voice_context" => "Needs clarification",
                _ => "Working",
            };
        }
    }

    public bool Active => Status is not (CompletedStatus or FailedStatus or CancelledStatus);

    public IAsyncRelayCommand ApproveCommand { get; private set; }

    public IAsyncRelayCommand RejectCommand { get; private set; }

    public IAsyncRelayCommand CancelCommand { get; }

    public VoiceTaskViewModel(
        string runId,
        IVoiceSessionDataService data,
        IDispatcherService dispatcher,
        string? conversationId = null,
        int activityNumber = 0)
    {
        ActivityNumber = activityNumber;
        RunId = runId;
        this.data = data;
        this.dispatcher = dispatcher;
        this.conversationId = conversationId;
        AnswerCommand = new AsyncRelayCommand(AnswerAsync, () => busy == 0 && NeedsClarification && !AnswerPending && !string.IsNullOrWhiteSpace(AnswerDraft));
        (ApproveCommand, RejectCommand) = CreateDecisionCommands();
        CancelCommand = new AsyncRelayCommand(async () => await ExecuteAsync(() => data.CancelTaskAsync(RunId)), () => busy == 0 && Active);
    }

    private (IAsyncRelayCommand Approve, IAsyncRelayCommand Reject) CreateDecisionCommands()
    {
        // A queued click must never follow the task to a replacement request, even if its ID is reused.
        var generation = ++decisionGeneration;

        IAsyncRelayCommand Bind(bool approve) => new AsyncRelayCommand(
            () => generation == decisionGeneration ? DecideAsync(approve) : Task.CompletedTask,
            () => generation == decisionGeneration && busy == 0 && (approve ? CanSubmitApproval : PendingApproval));

        return (Bind(true), Bind(false));
    }

    public Task RefreshAsync(CancellationToken cancellationToken)
    {
        lock (refreshGate)
        {
            if (refresh is { IsCompleted: false })
                return refresh.WaitAsync(cancellationToken);

            return refresh = RefreshCoreAsync(cancellationToken);
        }
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        var next = await data.GetTaskAsync(RunId, cancellationToken);

        if (!ShouldApply(next))
            return;

        var completed = await ReadResultAsync(next, cancellationToken);
        var approval = JsonSerializer.Serialize(next.PendingApproval);
        var schedules = approval != approvalVersion && MailSchedules != null && next.PendingApproval?.Status == PendingStatus
            ? await MailSchedules.VerifyAsync(next.PendingApproval, cancellationToken) : null;

        await dispatcher.RunOnUIThreadAsync(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
                ApplySnapshot(next, completed?.Message, approval, schedules);
        });
    }

    private bool ShouldApply(RunRecoveryResponseDto next)
    {
        if (next.RunId != RunId || (conversationId != null && next.ConversationId != conversationId) || (snapshot != null && next.ConversationId != snapshot.ConversationId))
            throw new InvalidDataException("Task response does not belong to this conversation.");

        return snapshot == null || next.LatestSequence >= snapshot.LatestSequence && (Active || IsTerminal(next.Status));
    }

    private static bool IsTerminal(string status) => status is CompletedStatus or FailedStatus or CancelledStatus;

    private async Task<RunResultResponseDto?> ReadResultAsync(RunRecoveryResponseDto next, CancellationToken cancellationToken)
    {
        if (!IsTerminal(next.Status))
            return null;

        var completed = await data.GetTaskResultAsync(RunId, cancellationToken);
        if (completed != null && completed.RunId != RunId)
            throw new InvalidDataException("Task result does not belong to this Run.");

        if (completed?.Message is { ConversationId.Length: > 0 } resultMessage && resultMessage.ConversationId != next.ConversationId)
            throw new InvalidDataException("Result message does not belong to this conversation.");

        return completed;
    }

    private void ApplySnapshot(RunRecoveryResponseDto next, ChatMessageDto? resultMessage, string approval, VerifiedMailSchedules? schedules)
    {
        var approvalChanged = approval != approvalVersion;
        if (approvalChanged)
            (ApproveCommand, RejectCommand) = CreateDecisionCommands();

        snapshot = next;
        Status = next.Status;

        ReconcileClarification(next);
        var marker = ReconcileApprovalDecision(next);
        PublishResult(next, resultMessage);
        UpdateContent(next, resultMessage);
        if (approvalChanged)
            UpdateApproval(next, approval, schedules);

        UpdateError(next, marker);
        RefreshCommands();
    }

    private void ReconcileClarification(RunRecoveryResponseDto next)
    {
        var answerMarker = data.GetPendingClarification(RunId);
        var answerFailed = answerMarker != null && next.VoiceContext?.Identity == answerMarker && next.VoiceContext.AnswerFailure is { CommandId.Length: > 0 } failure && failure.CommandId == data.GetPendingClarificationCommandId(RunId);

        if (answerMarker != null && (!NeedsClarification || next.VoiceContext?.Identity != answerMarker || answerFailed))
            data.ClearClarification(RunId, answerMarker);
    }

    private string? ReconcileApprovalDecision(RunRecoveryResponseDto next)
    {
        var marker = data.GetPendingApprovalDecision(RunId);

        if (marker != null && (!Active || next.PendingApproval?.Status != PendingStatus || next.PendingApproval.ApprovalRequestId != marker))
        {
            data.ClearApprovalDecision(RunId, marker);
            marker = null;
        }

        return marker;
    }

    private void PublishResult(RunRecoveryResponseDto next, ChatMessageDto? resultMessage)
    {
        if (resultMessage != null)
        {
            foreach (var tool in resultMessage.Content.Where(item => item.Type == "tool_invocation"))
                tool.TerminalTaskStatus = next.Status;

            Result = ChatContentText.CombineText(resultMessage.Content);

            var serialized = JsonSerializer.Serialize(resultMessage);

            if (resultVersion != serialized)
            {
                resultVersion = serialized;
                MessageUpdated?.Invoke(resultMessage);
            }
        }

        ResultMessageId = resultMessage?.Id;
        OnPropertyChanged(nameof(ResultMessageId));
    }

    private void UpdateContent(RunRecoveryResponseDto next, ChatMessageDto? resultMessage)
    {
        var items = (resultMessage?.Content ?? next.PartialMessage?.ContentItems ?? []).Where(item => !(NeedsAttention && item.Type == "tool_invocation" && (item.Status == "requires_approval" || item.PendingApproval != null))).ToList();
        var version = JsonSerializer.Serialize(items);

        if (version != contentVersion)
        {
            contentVersion = version;
            ReconcileContent(items);
        }

        foreach (var row in Content)
            row.RefreshTaskStatus(Status);
    }

    private void UpdateApproval(RunRecoveryResponseDto next, string approval, VerifiedMailSchedules? schedules)
    {
        approvalVersion = approval;
        ApprovalCalls.Clear();

        foreach (var tool in (next.PendingApproval?.GatedToolCalls ?? []).Where(tool => tool != null))
            ApprovalCalls.Add(new(tool, schedules));

        OnPropertyChanged(nameof(ApproveCommand));
        OnPropertyChanged(nameof(RejectCommand));
    }

    private void UpdateError(RunRecoveryResponseDto next, string? marker)
    {
        var envelopeError = next.PendingApproval is { Status: PendingStatus } pending ? ToolApprovalEnvelopePolicy.Error(pending) : null;
        if (AnswerPending)
            Error = "Waiting for GAIA to confirm your answer. It will not be sent again.";
        else if (marker != null)
            Error = "Waiting for GAIA to confirm the previous approval decision. It will not be sent again.";
        else
            Error = envelopeError ?? (next.VoiceContext?.AnswerFailure != null ? "GAIA could not interpret the previous answer. Review the question and send a new answer." : next.ErrorMessage ?? "");
    }

    private void ReconcileContent(List<MessageContentItem> items)
    {
        var available = Content.ToList();

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var key = ContentKey(item);
            var existing = available.FirstOrDefault(row => key != null ? ContentKey(row.Item) == key : JsonSerializer.Serialize(row.Item) == JsonSerializer.Serialize(item));

            if (existing == null)
                Content.Insert(index, new(item, data));
            else
            {
                available.Remove(existing);

                var oldIndex = Content.IndexOf(existing);

                if (oldIndex != index)
                    Content.Move(oldIndex, index);

                UpdateItem(existing.Item, item);
            }
        }

        while (Content.Count > items.Count)
            Content.RemoveAt(Content.Count - 1);
        MessageContentSpacing.ApplyLive(Content.Select(row => row.Item));
        foreach (var row in Content) row.RefreshSpacing();
    }

    private void UpdateItem(MessageContentItem current, MessageContentItem item)
    {
        if (item.Type == "tool_invocation")
        {
            toolInvocations.Merge(current, item, RunId, null);
            return;
        }

        current.Text = item.Text;
        current.Url = item.Url;
        current.UrlExpiresAt = item.UrlExpiresAt;
        current.FileName = item.FileName;
        current.MimeType = item.MimeType;
        current.FileSize = item.FileSize;
    }

    private static string? ContentKey(MessageContentItem item)
    {
        if (item.ContentItemId is { Length: > 0 } contentId)
            return $"{item.Type}:content:{contentId}";

        if (item.ToolInvocationId is { Length: > 0 } invocationId)
            return $"{item.Type}:tool:{invocationId}";

        if (item.MediaId is { Length: > 0 } mediaId)
            return $"{item.Type}:media:{mediaId}";

        return null;
    }

    private Task AnswerAsync()
    {
        var viewed = snapshot?.VoiceContext;
        var text = AnswerDraft.Trim();

        if (viewed == null || !NeedsClarification || AnswerPending || text.Length == 0)
            return Task.CompletedTask;

        var fingerprint = JsonSerializer.Serialize(viewed);

        return ExecuteAsync(async () =>
        {
            await RefreshAsync(CancellationToken.None);

            if (!NeedsClarification || JsonSerializer.Serialize(snapshot?.VoiceContext) != fingerprint)
                throw new InvalidOperationException("The question changed. Review its current details before answering.");

            var commandId = Guid.NewGuid().ToString();

            if (!data.TryMarkClarification(RunId, viewed.Identity, commandId))
                throw new InvalidOperationException("Your previous answer is still awaiting confirmation.");

            await dispatcher.RunOnUIThreadAsync(RefreshCommands);
            await data.AnswerClarificationAsync(viewed, text, commandId);
            await dispatcher.RunOnUIThreadAsync(() =>
            {
                if (AnswerDraft.Trim() == text)
                    AnswerDraft = "";
            });
        });
    }

    private Task DecideAsync(bool approved)
    {
        var viewed = snapshot?.PendingApproval;

        if (viewed == null || !PendingApproval || (approved && !CanSubmitApproval))
            return Task.CompletedTask;

        var fingerprint = JsonSerializer.Serialize(viewed);

        return ExecuteAsync(async () =>
        {
            await RefreshAsync(CancellationToken.None);

            if (approved && !CanSubmitApproval)
                throw new InvalidOperationException("Answer the current task question before approving.");

            if (!PendingApproval || JsonSerializer.Serialize(snapshot?.PendingApproval) != fingerprint)
                throw new InvalidOperationException("The approval changed. Review its current arguments before deciding.");

            if (!data.TryMarkApprovalDecision(RunId, viewed.ApprovalRequestId))
                throw new InvalidOperationException("An earlier approval decision is still awaiting confirmation.");

            await dispatcher.RunOnUIThreadAsync(RefreshCommands);
            if (!CurrentMailSession)
            {
                data.ClearApprovalDecision(RunId, viewed.ApprovalRequestId);
                return;
            }

            await data.DecideApprovalAsync(RunId, viewed.ApprovalRequestId, approved);
        });
    }

    private async Task ExecuteAsync(Func<Task> operation)
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            return;

        try
        {
            await dispatcher.RunOnUIThreadAsync(RefreshCommands);
            await operation();
            await RefreshAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            await dispatcher.RunOnUIThreadAsync(() => Error = exception.Message);
        }
        finally
        {
            Interlocked.Exchange(ref busy, 0);
            await dispatcher.RunOnUIThreadAsync(RefreshCommands);
        }
    }

    private void RefreshCommands()
    {
        OnPropertyChanged(nameof(CanSubmitApproval));
        OnPropertyChanged(nameof(PendingApproval));
        OnPropertyChanged(nameof(ApprovalSummary));
        OnPropertyChanged(nameof(ApprovalArguments));
        OnPropertyChanged(nameof(Active));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ActivityTitle));
        OnPropertyChanged(nameof(DisplayStatus));
        OnPropertyChanged(nameof(NeedsAttention));
        OnPropertyChanged(nameof(ClarificationQuestion));
        OnPropertyChanged(nameof(NeedsClarification));
        OnPropertyChanged(nameof(AnswerPending));
        AnswerCommand.NotifyCanExecuteChanged();
        ApproveCommand.NotifyCanExecuteChanged();
        RejectCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
    }
}
