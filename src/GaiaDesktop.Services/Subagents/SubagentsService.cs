using System.Collections.Concurrent;
using System.Diagnostics;
using Gaia.Sdk.Core;
using Gaia.Sdk.Conversations;
using Gaia.Sdk.Runs;
using Gaia.Sdk.Subagents;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Services.Subagents;

namespace GaiaDesktop.Services.Subagents;

public sealed class SubagentsService(ISubagentsClient subagents, IRunsClient runs, IConversationsClient conversations,
    IGaiaTokenProvider? tokenProvider = null, IGaiaEndpointProvider? endpointProvider = null) : ISubagentsService
{
    private readonly ConcurrentDictionary<string, (long Generation, string Endpoint, IReadOnlyList<SubagentDto> Workers)> _settledParents = new();
    // Memory-only, scoped to the signed-in authorization and API. Navigation does not retire an instruction.
    private readonly ConcurrentDictionary<(long Generation, string Endpoint, string Worker), SubagentFollowUpOperation> _pendingFollowUps = new();
    private (long Generation, string Endpoint, string Worker) OperationScope(string id) =>
        ((tokenProvider as IGaiaAuthorizationNotifications)?.AuthorizationGeneration ?? 0, endpointProvider?.ApiBaseUrl ?? "", id);
    public SubagentFollowUpOperation? GetPendingFollowUp(string id)
    {
        var scope = OperationScope(id);
        foreach (var stale in _pendingFollowUps.Keys.Where(key => key.Generation != scope.Generation || key.Endpoint != scope.Endpoint))
            _pendingFollowUps.TryRemove(stale, out _);
        return _pendingFollowUps.TryGetValue(scope, out var operation) ? operation : null;
    }


    public async Task<string?> GetActiveParentRunIdAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        var scope = OperationScope("");
        var parents = await runs.ListRunsAsync(conversationId, 20, cancellationToken: cancellationToken);
        if (scope != OperationScope(""))
            throw new OperationCanceledException("The signed-in account or API changed during activity recovery.");
        return parents.FirstOrDefault(parent => parent.ConversationId == conversationId && parent.SubagentId == null
            && parent.ParentRunId == null && parent.Status is "queued" or "running")?.Id;
    }

    public async Task<SubagentActivity> GetActivityAsync(string conversationId, string parentRunId, CancellationToken cancellationToken = default)
    {
        var parent = await runs.GetRunAsync(parentRunId, cancellationToken);
        if (parent.Id != parentRunId || parent.ConversationId != conversationId || parent.SubagentId != null)
            throw new InvalidDataException("The parent Run does not belong to this call.");
        var workers = await ReadWorkersAsync(parentRunId, cancellationToken);
        if (workers.Any(worker => worker.ParentConversationId is { } owner ? owner != conversationId : worker.ParentRunId != parentRunId))
            throw new InvalidDataException("The workers do not belong to this task.");
        return new(parent, workers);
    }

    public async Task<IReadOnlyList<SubagentActivity>> ListActivitiesAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        var authorization = tokenProvider as IGaiaAuthorizationNotifications;
        var generation = authorization?.AuthorizationGeneration;
        var endpoint = endpointProvider?.ApiBaseUrl;
        var parents = await runs.ListSubagentParentRunsAsync(conversationId, 200, cancellationToken);
        // Parent lookups are independent; cursor pages within each parent remain sequential.
        using var gate = new SemaphoreSlim(4);
        var activities = await Task.WhenAll(parents.Where(parent => parent.ConversationId == conversationId).Select(async parent =>
        {
            IReadOnlyList<SubagentDto> workers;
            if (generation.HasValue && endpoint != null && _settledParents.TryGetValue(parent.Id, out var cached)
                && cached.Generation == generation && cached.Endpoint == endpoint)
                workers = cached.Workers;
            else
            {
                await gate.WaitAsync(cancellationToken);
                try { workers = await ReadWorkersAsync(parent.Id, cancellationToken); }
                finally { gate.Release(); }
                if (generation.HasValue && endpoint != null && parent.Status is "completed" or "failed" or "cancelled"
                    && workers.All(worker => worker.State == "closed") && authorization!.AuthorizationGeneration == generation)
                {
                    if (_settledParents.Count > 512) _settledParents.Clear();
                    _settledParents[parent.Id] = (generation.Value, endpoint, workers);
                }
            }
            if (workers.Any(worker => worker.ParentConversationId is { } owner ? owner != conversationId : worker.ParentRunId != parent.Id))
                throw new InvalidDataException("The workers do not belong to this conversation.");
            return workers.Count == 0 ? null : new SubagentActivity(parent, workers);
        }));
        if (generation.HasValue && authorization!.AuthorizationGeneration != generation)
            throw new OperationCanceledException("The signed-in account changed during activity recovery.");
        return activities.OfType<SubagentActivity>().ToList();
    }

    private async Task<IReadOnlyList<SubagentDto>> ReadWorkersAsync(string parentId, CancellationToken cancellationToken)
    {
        var workers = new List<SubagentDto>();
        string? cursor = null;
        do
        {
            var page = await subagents.ListAsync(parentId, cursor, cancellationToken: cancellationToken);
            workers.AddRange(page.Subagents);
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));
        return workers;
    }

    public async Task<SubagentDetail> GetDetailAsync(string id, CancellationToken cancellationToken = default)
    {
        var worker = await subagents.GetAsync(id, cancellationToken);
        if (worker.Id != id) throw new InvalidOperationException("The worker response does not match this request.");
        var history = new List<RunDto>();
        string? cursor = null;
        do
        {
            var page = await subagents.ListRunsAsync(id, cursor, cancellationToken: cancellationToken);
            history.AddRange(page.Runs);
            cursor = page.NextCursor;
        } while (!string.IsNullOrEmpty(cursor));
        var messages = await conversations.GetMessagesByConversationIdAsync(worker.ConversationId, true, cancellationToken);
        var runId = worker.CurrentRunId ?? worker.LatestRunId;
        var recovery = string.IsNullOrWhiteSpace(runId) ? null : await runs.GetRunRecoveryAsync(runId, cancellationToken);
        if (recovery != null && (recovery.RunId != runId || recovery.ConversationId != worker.ConversationId))
            throw new InvalidOperationException("The run response does not match this worker.");
        foreach (var run in history.Where(run => run.ConversationId == worker.ConversationId
            && run.Status is "completed" or "failed" or "cancelled"))
        {
            var message = messages.FirstOrDefault(message => message.Id == run.ResultMessageId && message.ConversationId == worker.ConversationId);
            AnnotateTerminalTools(message?.Content ?? [], run.Status);
        }
        if (recovery != null) AnnotateTerminalTools(recovery.PartialMessage?.ContentItems ?? [], recovery.Status);
        return new(worker, history, messages.ToList(), recovery);
    }

    private static void AnnotateTerminalTools(IEnumerable<MessageContentItem> content, string status)
    {
        if (status is not ("completed" or "failed" or "cancelled")) return;
        foreach (var tool in content.Where(item => item.Type == "tool_invocation")) tool.TerminalTaskStatus = status;
    }

    public Task<RunDto> FollowUpAsync(string id, string text, string idempotencyKey, CancellationToken cancellationToken = default) =>
        FollowUpCoreAsync(id, text, idempotencyKey, null, cancellationToken);
    public Task<RunDto> FollowUpForParentAsync(string id, string text, string idempotencyKey, string parentRunId, CancellationToken cancellationToken = default) =>
        FollowUpCoreAsync(id, text, idempotencyKey, parentRunId, cancellationToken);
    private async Task<RunDto> FollowUpCoreAsync(string id, string text, string idempotencyKey, string? parentRunId, CancellationToken cancellationToken)
    {
        _ = GetPendingFollowUp(id); // Retire private in-memory state from an old account/endpoint.
        var scope = OperationScope(id);
        var operation = _pendingFollowUps.GetOrAdd(scope, _ => new(text, idempotencyKey, parentRunId));
        if (operation.Text != text || operation.ParentRunId != parentRunId)
            throw new InvalidOperationException("Retry the pending instruction before starting another one.");
        void ForgetMatchingOperation() =>
            ((ICollection<KeyValuePair<(long Generation, string Endpoint, string Worker), SubagentFollowUpOperation>>)_pendingFollowUps)
                .Remove(new(scope, operation));
        try
        {
            var run = await subagents.CreateRunAsync(id,
                new SubagentRunRequest { ParentRunId = operation.ParentRunId, Content = [new MessageContentInputDto { Type = "text", Text = operation.Text }] }, operation.Key, cancellationToken);
            // An old response cannot clear an operation started by another inspector.
            ForgetMatchingOperation();
            return run;
        }
        catch (GaiaApiException error) when ((int)error.StatusCode is >= 400 and < 500
            && ((int)error.StatusCode is not (408 or 409 or 429)
                || (int)error.StatusCode == 409 && error.Code is "parent_run_closed" or "subagent_parent_closed")
            && error.Retryable != true)
        {
            // A definitive non-admission response permits a corrected user operation.
            ForgetMatchingOperation();
            throw;
        }
    }

    public Task StopAsync(string runId, CancellationToken cancellationToken = default) => runs.CancelRunAsync(runId, cancellationToken);
    public Task<SubagentDto> CloseAsync(string id, CancellationToken cancellationToken = default) => subagents.CloseAsync(id, cancellationToken);

    public async Task DecideApprovalAsync(string runId, string conversationId, string approvalRequestId, bool approve, CancellationToken cancellationToken = default)
    {
        var recovery = await runs.GetRunRecoveryAsync(runId, cancellationToken);
        if (recovery.RunId != runId || recovery.ConversationId != conversationId
            || recovery.PendingApproval?.ApprovalRequestId != approvalRequestId || recovery.PendingApproval.Status != "pending")
            throw new InvalidOperationException("This approval has changed. Refresh the worker to review its current request.");
        if (approve) await runs.ApproveRunApprovalAsync(runId, approvalRequestId, cancellationToken);
        else await runs.RejectRunApprovalAsync(runId, approvalRequestId, cancellationToken);
    }

    public async Task WatchRunAsync(string runId, int afterSequence, Func<Task> changed, CancellationToken cancellationToken = default)
    {
        var lastProgress = Stopwatch.StartNew();
        await foreach (var block in runs.StreamRunEventBlocksAsync(runId, afterSequence, cancellationToken))
        {
            var eventName = block.Split('\n').LastOrDefault(line => line.StartsWith("event:", StringComparison.Ordinal))?[6..].Trim() ?? "";
            var checkpoint = eventName.StartsWith("approval.", StringComparison.Ordinal) || eventName == "message.completed"
                || eventName.StartsWith("run.", StringComparison.Ordinal);
            var progress = eventName.StartsWith("message.", StringComparison.Ordinal) || eventName.StartsWith("tool.", StringComparison.Ordinal) || eventName == "subagent.progress";
            if (checkpoint || (progress && lastProgress.ElapsedMilliseconds >= 750))
            { await changed(); lastProgress.Restart(); }
            if (eventName is "approval.required" or "run.completed" or "run.failed" or "run.cancelled") return;
        }
    }
}
