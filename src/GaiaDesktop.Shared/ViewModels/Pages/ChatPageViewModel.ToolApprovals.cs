using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Models.Integrations;
using GaiaDesktop.Shared.Services.Runs;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private const string PendingStatus = "pending";

    private readonly ToolInvocationReconciler _toolInvocations = new();
    private CancellationTokenSource _approvalContextCts = new();
    private int _approvalContextVersion;
    private string? _currentRunId;
    private readonly Dictionary<(string ConversationId, string RunId), (int Sequence, string RequestId)> _approvalRevisions = new();
    private readonly HashSet<ToolApprovalMessageViewModel> _approvalObservers = new();
    private readonly MailScheduleSession? _mailSchedules;

    private async Task ObservePendingApprovalAsync(ToolApprovalMessageViewModel approval)
    {
        var version = _approvalContextVersion;
        var cancellationToken = _approvalContextCts.Token;

        if (!IsCurrentApproval(approval, version) || !approval.IsPending || approval.NeedsRecovery || !_approvalObservers.Add(approval))
            return;

        try
        {
            if (_mailSchedules != null)
                await approval.VerifyMailSchedulesAsync(_mailSchedules, cancellationToken);

            await PollPendingApprovalAsync(approval, version, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing the approval view ends observation.
        }
        catch (Exception ex)
        {
            _loggerService.Error(ex, "Failed to observe pending Run approval.");
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsCurrentApproval(approval, version) && approval.IsPending && !approval.IsDecisionInFlight)
                    approval.MarkRecoveryRequired("Approval status is unavailable. Recover status before deciding.");
            });
        }
        finally
        {
            await _dispatcherService.RunOnUIThreadAsync(() => _approvalObservers.Remove(approval));
        }
    }

    private async Task PollPendingApprovalAsync(ToolApprovalMessageViewModel approval, int version, CancellationToken cancellationToken)
    {
        while (IsCurrentApproval(approval, version) && approval.IsPending && !approval.NeedsRecovery)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);

            if (!IsCurrentApproval(approval, version) || !approval.IsPending || approval.NeedsRecovery)
                return;

            if (!approval.IsDecisionInFlight)
                await ObservePendingApprovalOnceAsync(approval, version, cancellationToken);
        }
    }

    private async Task ObservePendingApprovalOnceAsync(ToolApprovalMessageViewModel approval, int version, CancellationToken cancellationToken)
    {
        if (!IsCurrentApproval(approval, version) || !approval.IsPending || approval.IsDecisionInFlight)
            return;

        var recovery = await _runService.RecoverRunApprovalAsync(approval.RunId, approval.ConversationId, approval.Approval.ApprovalRequestId, approval.LatestSequence, cancellationToken);

        if (recovery.PendingApproval?.ApprovalRequestId == approval.Approval.ApprovalRequestId && recovery.PendingApproval.Status == PendingStatus)
        {
            approval.CheckMailPreview(recovery.PendingApproval);
            return;
        }

        if (recovery.StatusDetail == "waiting_for_approval" && recovery.PendingApproval == null)
            throw new InvalidOperationException("Recovery is missing the pending approval.");

        if (_runService.GetApprovalSubmissionState(approval.RunId, approval.Approval.ApprovalRequestId) is not (RunApprovalSubmissionState.Approved or RunApprovalSubmissionState.Rejected or RunApprovalSubmissionState.Resolved))
            throw new InvalidOperationException("Recovery did not confirm an approval decision.");

        var observedDecision = false;
        await _dispatcherService.RunOnUIThreadAsync(() =>
        {
            if (!IsCurrentApproval(approval, version) || !approval.IsPending || approval.IsDecisionInFlight)
                return;

            ApplyApprovalRecoveryTools(recovery);
            ApplyKnownApprovalSubmission(approval);
            observedDecision = true;

            if (recovery.PendingApproval is { Status: PendingStatus } next)
                AddOrReplaceApprovalMessage(CreateToolApprovalMessage(approval.RunId, next, recovery.LatestSequence));
        });

        if (observedDecision && IsCurrentApproval(approval, version))
            await ContinueAcknowledgedApprovalAsync(approval, version, cancellationToken);
    }

    private void ApplyApprovalRecoveryTools(RunRecoveryResponseDto recovery)
    {
        foreach (var item in recovery.PartialMessage?.ContentItems ?? [])
        {
            if (item.Type == ToolInvocationType)
                UpsertAssistantContentItem(item, runId: recovery.RunId, sequence: recovery.LatestSequence);
        }
    }

    private void InvalidateApprovalContext()
    {
        StopSubagentRecovery();
        if (_conversationRecoveryOwnsTyping) { _conversationRecoveryOwnsTyping = false; IsTyping = false; }
        _approvalContextVersion++;
        _approvalContextCts.Cancel();
        _approvalContextCts.Dispose();
        _approvalContextCts = new CancellationTokenSource();
    }

    private void OnApprovalLogoutRequested(object? sender, LogoutRequestedEvent args)
    {
        ResetVoiceContext();
        _discardComposerDraft = true;
        Inspector?.Dispose();
        SavedImageReferences.Clear();
        AttachedImages.Clear();
        UserInput = string.Empty;
        NotifySavedImagesChanged();
        IsActiveViewModel = false;
        InvalidateApprovalContext();
        _currentRunId = null;
        _approvalRevisions.Clear();

        foreach (var approval in Messages.OfType<ToolApprovalMessageViewModel>())
            approval.MarkRecoveryRequired("Sign in again to recover this Run.");
    }

    private bool IsCurrentResponse(int version, string? conversationId) => version == _approvalContextVersion && !_isDisposed && IsActiveViewModel && conversationId == CurrentConversation.Id;

    private bool IsCurrentApproval(ToolApprovalMessageViewModel approval, int version) => IsCurrentResponse(version, approval.ConversationId) && Messages.Contains(approval) && !string.IsNullOrWhiteSpace(approval.ConversationId) && (_currentRunId == null || _currentRunId == approval.RunId) && (!_approvalRevisions.TryGetValue((approval.ConversationId, approval.RunId), out var revision) || revision.RequestId == approval.Approval.ApprovalRequestId);

    private bool AcceptRunResponse(ChatResponseDto response)
    {
        if (string.IsNullOrEmpty(response.RunId))
            return true;

        if (_currentRunId != null && _currentRunId != response.RunId)
            return false;

        _currentRunId = response.RunId;
        if (_activeRunAssistantMessage != null && string.IsNullOrEmpty(_activeRunAssistantMessage.RealtimeSessionId))
            _activeRunAssistantMessage.SourceRunId ??= response.RunId;

        return true;
    }

    private void ApplyKnownApprovalSubmission(ToolApprovalMessageViewModel approval)
    {
        switch (_runService.GetApprovalSubmissionState(approval.RunId, approval.Approval.ApprovalRequestId))
        {
            case RunApprovalSubmissionState.Approved:
                approval.MarkDecisionRecorded("approved");
                break;
            case RunApprovalSubmissionState.Rejected:
                approval.MarkDecisionRecorded("rejected");
                break;
            case RunApprovalSubmissionState.Resolved:
                if (approval.IsPending)
                    approval.MarkDecisionResolved();
                break;
            case RunApprovalSubmissionState.Uncertain:
            case RunApprovalSubmissionState.Submitting:
                approval.MarkRecoveryRequired("Submission is unconfirmed. Recover server status before retrying.");
                break;
        }

        ApplyAcknowledgedToolStatus(approval);
    }

    private bool RememberApprovalContext(ToolApprovalMessageViewModel approval)
    {
        var tools = Messages.Where(message => !message.IsUser && string.IsNullOrWhiteSpace(message.RealtimeSessionId)).SelectMany(message => message.Content).Where(item => _toolInvocations.IsTrackedInRun(item, approval.RunId) && item.Type == ToolInvocationType && item.Status == "requires_approval" && (!string.IsNullOrEmpty(item.ToolInvocationId) || !string.IsNullOrEmpty(item.ContentItemId)) && (item.PendingApproval == null || item.PendingApproval.ApprovalRequestId == approval.Approval.ApprovalRequestId)).ToList();
        var index = Messages.IndexOf(approval);

        return _runService.RememberApproval(new RunApprovalRecoveryContext(approval.ConversationId, approval.RunId, approval.Approval, approval.LatestSequence, tools, index < 0 ? Messages.Count : index));
    }

    private void RememberApprovalToolState(
        MessageContentItem item,
        string? runId,
        int? sequence,
        bool authoritative = false)
    {
        if (runId != null && CurrentConversation.Id != null && item.Type == ToolInvocationType)
        {
            var resolvedRequests = _runService.UpdateApprovalToolState(CurrentConversation.Id, runId, item, sequence, authoritative);

            foreach (var approval in Messages.OfType<ToolApprovalMessageViewModel>().Where(approval => approval.ConversationId == CurrentConversation.Id && approval.RunId == runId && resolvedRequests.Contains(approval.Approval.ApprovalRequestId)))
                approval.MarkDecisionResolved();
        }
    }

    private void ApplyAcknowledgedToolStatus(ToolApprovalMessageViewModel approval)
    {
        var context = _runService.GetApprovalRecoveryContexts(approval.ConversationId).FirstOrDefault(item => item.RunId == approval.RunId && item.Approval.ApprovalRequestId == approval.Approval.ApprovalRequestId);

        if (context != null)
            ApplyAcknowledgedToolStatus(context);
    }

    private void ApplyAcknowledgedToolStatus(RunApprovalRecoveryContext context)
    {
        var status = _runService.GetApprovalSubmissionState(context.RunId, context.Approval.ApprovalRequestId) switch
        {
            RunApprovalSubmissionState.Approved => "approved",
            RunApprovalSubmissionState.Rejected => "rejected",
            _ => null,
        };

        if (status == null || context.ConversationId != CurrentConversation.Id)
            return;

        foreach (var saved in context.ToolInvocations)
        {
            var original = FindOriginalToolInvocation(saved, context.RunId, null);

            if (!original.HasValue || !string.IsNullOrWhiteSpace(original.Value.Message.RealtimeSessionId))
                continue;

            // The HTTP ACK confirms this exact approval, but supplies no newer event sequence.
            _toolInvocations.Merge(original.Value.Item, new MessageContentItem { Type = ToolInvocationType, ToolInvocationId = saved.ToolInvocationId, ContentItemId = saved.ContentItemId, Status = status, }, context.RunId, null);
            RememberApprovalToolState(original.Value.Item, context.RunId, null);
        }
    }

    private void RestoreApprovalRecoveryContexts()
    {
        if (CurrentConversation.Id == null)
            return;

        foreach (var context in _runService.GetApprovalRecoveryContexts(CurrentConversation.Id))
        {
            var state = _runService.GetApprovalSubmissionState(context.RunId, context.Approval.ApprovalRequestId);

            if (state == RunApprovalSubmissionState.None)
                continue;

            RestoreApprovalToolState(context);
            ApplyAcknowledgedToolStatus(context);

            if (context.RecoveryCompleted)
                continue;

            var approval = CreateToolApprovalMessage(context.RunId, context.Approval, context.LatestSequence);
            AddOrReplaceApprovalMessage(approval);

            if (!Messages.Contains(approval))
                continue;

            approval.MarkRecoveryRequired(approval.IsPending ? "Submission is unconfirmed. Recover server status before retrying." : "Decision recorded. Recover Run status to reconnect.");

            var afterTools = context.ToolInvocations.Select(item => FindOriginalToolInvocation(item, context.RunId, null)).Where(item => item.HasValue).Select(item => Messages.IndexOf(item!.Value.Message) + 1).DefaultIfEmpty(0).Max();
            Messages.Move(Messages.IndexOf(approval), Math.Clamp(Math.Max(context.MessageIndex, afterTools), 0, Messages.Count - 1));
        }
    }

    private void RestoreApprovalToolState(RunApprovalRecoveryContext context)
    {
        ChatMessageViewModel? restoredMessage = null;

        foreach (var saved in context.ToolInvocations)
        {
            var original = FindOriginalToolInvocation(saved, context.RunId, null);

            if (original.HasValue)
            {
                // The retained item was observed first; a stale reload cannot replace its terminal outcome.
                _toolInvocations.Merge(saved, original.Value.Item, context.RunId, null);
                _toolInvocations.Track(saved, context.RunId, context.LatestToolSequence ?? context.LatestSequence);

                var index = original.Value.Message.Content.IndexOf(original.Value.Item);
                original.Value.Message.Content[index] = saved;
                RememberApprovalToolState(saved, context.RunId, context.LatestToolSequence);
                continue;
            }

            if (restoredMessage == null)
            {
                restoredMessage = new ChatMessageViewModel
                {
                    Role = "assistant",
                    ConversationId = context.ConversationId
                };
                Messages.Insert(Math.Clamp(context.MessageIndex, 0, Messages.Count), restoredMessage);
            }

            _toolInvocations.Track(saved, context.RunId, context.LatestToolSequence ?? context.LatestSequence);
            restoredMessage.Content.Add(saved);
        }
    }

    private async Task RecoverApprovalDecisionAsync(ToolApprovalMessageViewModel approval)
    {
        var version = _approvalContextVersion;
        var cancellationToken = _approvalContextCts.Token;

        if (!IsCurrentApproval(approval, version) || !approval.TryBeginRecovery())
            return;

        approval.MarkRecoveryRequired("Recovering server status...");

        try
        {
            var recovery = await _runService.RecoverRunApprovalAsync(approval.RunId, approval.ConversationId, approval.Approval.ApprovalRequestId, approval.LatestSequence, cancellationToken);

            ValidateApprovalRecovery(approval, recovery);

            var retryAllowed = false;
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                retryAllowed = ApplyRecoveredDecision(approval, recovery, version);
            });

            if (!retryAllowed && IsCurrentApproval(approval, version))
                await ContinueAcknowledgedApprovalAsync(approval, version, cancellationToken);
        }
        catch (Exception ex)
        {
            _loggerService.Error(ex, "Failed to recover Run approval state.");
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsCurrentApproval(approval, version))
                    approval.MarkRecoveryRequired("Server status is unavailable. Recover status before retrying.");
            });
        }
        finally
        {
            await _dispatcherService.RunOnUIThreadAsync(approval.EndRecovery);
        }
    }

    private bool ApplyRecoveredDecision(ToolApprovalMessageViewModel approval, RunRecoveryResponseDto recovery, int version)
    {
        if (!IsCurrentApproval(approval, version))
            return false;

        ApplyApprovalRecoveryTools(recovery);
        ApplyKnownApprovalSubmission(approval);

        var pending = recovery.PendingApproval;

        if (pending?.ApprovalRequestId == approval.Approval.ApprovalRequestId && pending.Status == PendingStatus && approval.IsPending)
        {
            if (recovery.Status != "running" || recovery.StatusDetail != "waiting_for_approval" || _runService.GetApprovalSubmissionState(approval.RunId, pending.ApprovalRequestId) != RunApprovalSubmissionState.None)
                throw new InvalidOperationException("The pending approval cannot yet be retried.");

            approval.CheckMailPreview(pending);
            approval.MarkPendingRecovered();
            _ = ObservePendingApprovalAsync(approval);
            return true;
        }

        // A different checkpoint or a resumed/terminal Run cannot authorize a retry of this decision.
        if (pending?.ApprovalRequestId == approval.Approval.ApprovalRequestId)
            approval.MarkDecisionRecorded(pending.Status);
        else if (approval.IsPending)
            approval.MarkDecisionResolved();

        if (pending is { Status: PendingStatus } && pending.ApprovalRequestId != approval.Approval.ApprovalRequestId)
            AddOrReplaceApprovalMessage(CreateToolApprovalMessage(approval.RunId, pending, recovery.LatestSequence));

        return false;
    }

    private static void ValidateApprovalRecovery(ToolApprovalMessageViewModel approval, RunRecoveryResponseDto recovery)
    {
        if (recovery.RunId != approval.RunId || recovery.ConversationId != approval.ConversationId)
            throw new InvalidOperationException("Recovery did not match the approval's Run and conversation.");

        if (approval.LatestSequence.HasValue && recovery.LatestSequence < approval.LatestSequence.Value)
            throw new InvalidOperationException("Recovery is older than the approval request.");

        if (recovery.PendingApproval == null && recovery.StatusDetail == "waiting_for_approval")
            throw new InvalidOperationException("Recovery is missing the pending approval.");
    }

    private async Task ContinueAcknowledgedApprovalAsync(ToolApprovalMessageViewModel approval, int version, CancellationToken cancellationToken)
    {
        try
        {
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (!IsCurrentApproval(approval, version))
                    return;

                if (ReferenceEquals(_activeApprovalMessage, approval))
                    _activeApprovalMessage = null;

                SetTyping(true, resuming: true);
            });

            if (!IsCurrentApproval(approval, version))
                return;

            await _runService.ContinueRunStreamAsync(approval.RunId, approval.ConversationId, cancellationToken);
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                CompleteApprovalContinuation(approval, version);
            });
        }
        catch (Exception ex)
        {
            _loggerService.Error(ex, "Approval was recorded but Run continuation could not be recovered.");
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsCurrentApproval(approval, version))
                {
                    _runService.CompleteApprovalRecovery(approval.RunId, approval.Approval.ApprovalRequestId, completed: false);
                    approval.MarkRecoveryRequired("Decision recorded. Run updates are unavailable; recover status to reconnect.");
                }
            });
        }
        finally
        {
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                // A second checkpoint supersedes the first before its continuation returns.
                if (IsCurrentApproval(approval, version) ||
                    _activeApprovalMessage is { IsPending: true } next && next.RunId == approval.RunId && IsCurrentApproval(next, version))
                    IsTyping = false;
            });
        }
    }

    private void CompleteApprovalContinuation(ToolApprovalMessageViewModel approval, int version)
    {
        if (!IsCurrentApproval(approval, version))
            return;

        approval.MarkDecisionResolved(approval.Approval.Status switch
        {
            "approved" => "Approved",
            "rejected" => "Rejected",
            _ => "Decision recorded",
        });
        _runService.CompleteApprovalRecovery(approval.RunId, approval.Approval.ApprovalRequestId);

        if (_activeApprovalMessage == null)
            MarkActiveRunAssistantMessageComplete(approval.RunId);
    }

    private (ChatMessageViewModel Message, MessageContentItem Item)? FindOriginalToolInvocation(MessageContentItem update, string? runId, string? realtimeSessionId)
    {
        if (update.Type != ToolInvocationType)
            return null;

        foreach (var message in Messages.Where(message => !message.IsUser && (string.IsNullOrEmpty(message.ConversationId) || message.ConversationId == CurrentConversation.Id) && (realtimeSessionId == null || message.RealtimeSessionId == realtimeSessionId)))
        {
            var original = message.Content.FirstOrDefault(item => _toolInvocations.Matches(item, update, runId));

            if (original != null)
                return (message, original);
        }

        return null;
    }

    private bool AcceptApprovalRevision(ToolApprovalMessageViewModel approval)
    {
        var key = (approval.ConversationId, approval.RunId);
        var sequence = approval.LatestSequence ?? 0;

        if (_approvalRevisions.TryGetValue(key, out var current) && (sequence < current.Sequence || (sequence == current.Sequence && current.RequestId != approval.Approval.ApprovalRequestId)))
            return false;

        _approvalRevisions[key] = (sequence, approval.Approval.ApprovalRequestId);

        return true;
    }

    private void ReconcileLoadedToolInvocations()
    {
        var originals = new List<MessageContentItem>();

        foreach (var content in Messages.Where(message => !message.IsUser).Select(message => message.Content))
        {
            foreach (var item in content.Where(item => item.Type == ToolInvocationType).ToList())
            {
                var original = originals.FirstOrDefault(candidate => _toolInvocations.Matches(candidate, item, null));

                if (original == null)
                    originals.Add(item);
                else
                {
                    _toolInvocations.Merge(original, item, null, null);
                    content.Remove(item);
                }
            }
        }
    }
}
