using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Services.Runs;

namespace GaiaDesktop.Services.Runs;

public partial class RunService
{
    private readonly System.Threading.Lock _approvalContextLock = new();
    private readonly Dictionary<(string RunId, string RequestId), RunApprovalRecoveryContext> _approvalContexts = new();
    private ToolInvocationReconciler _approvalTools = new();

    public bool RememberApproval(RunApprovalRecoveryContext context)
    {
        if (string.IsNullOrWhiteSpace(context.ConversationId) || string.IsNullOrWhiteSpace(context.RunId) || string.IsNullOrWhiteSpace(context.Approval.ApprovalRequestId))
            return false;

        lock (_approvalContextLock)
        {
            var key = (context.RunId, context.Approval.ApprovalRequestId);

            if (_approvalContexts.TryGetValue(key, out var previous))
                return previous.ConversationId == context.ConversationId;

            var copy = CopyApprovalContext(context);
            copy.ToolInvocations.RemoveAll(item => _approvalContexts.Values.Any(existing => existing.RunId == context.RunId && existing.ToolInvocations.Any(original => _approvalTools.Matches(original, item, context.RunId))));

            foreach (var item in copy.ToolInvocations)
                _approvalTools.Track(item, context.RunId, context.LatestSequence);

            _approvalContexts[key] = copy;

            return true;
        }
    }

    public IReadOnlyList<RunApprovalRecoveryContext> GetApprovalRecoveryContexts(string conversationId)
    {
        lock (_approvalContextLock)
            return _approvalContexts.Values.Where(context => context.ConversationId == conversationId).OrderBy(context => context.MessageIndex).ThenBy(context => context.LatestSequence).Select(CopyApprovalContext).ToList();
    }

    public IReadOnlyList<string> UpdateApprovalToolState(
        string conversationId,
        string runId,
        MessageContentItem item,
        int? sequence,
        bool authoritative = false)
    {
        var resolvedRequests = new List<string>();
        lock (_approvalContextLock)
        {
            foreach (var (key, context) in _approvalContexts.ToArray())
            {
                if (context.RunId != runId || context.ConversationId != conversationId)
                    continue;

                var original = context.ToolInvocations.FirstOrDefault(candidate => _approvalTools.Matches(candidate, item, runId));

                if (original == null || !_approvalTools.Merge(original, item, runId, sequence))
                    continue;

                var decisionObserved = authoritative && sequence > (context.LatestSequence ?? 0) && item.Status is "approved" or "executing" or "completed" or "failed" or "rejected" or "denied" or "cancelled";
                _approvalContexts[key] = context with
                {
                    LatestToolSequence = Math.Max(context.LatestToolSequence ?? context.LatestSequence ?? 0, sequence ?? 0),
                    RecoveryCompleted = context.RecoveryCompleted || decisionObserved,
                };

                if (!decisionObserved)
                    continue;

                _approvalSubmissions.AddOrUpdate(key, RunApprovalSubmissionState.Resolved, (_, current) => current is RunApprovalSubmissionState.Approved or RunApprovalSubmissionState.Rejected ? current : RunApprovalSubmissionState.Resolved);
                resolvedRequests.Add(key.RequestId);
            }
        }

        return resolvedRequests;
    }

    public void CompleteApprovalRecovery(string runId, string approvalRequestId, bool completed = true)
    {
        lock (_approvalContextLock)
        {
            var key = (runId, approvalRequestId);

            if (_approvalContexts.TryGetValue(key, out var context))
                _approvalContexts[key] = context with
                {
                    RecoveryCompleted = completed
                };
        }
    }

    private void ClearApprovalRecoveryContexts()
    {
        lock (_approvalContextLock)
        {
            _approvalContexts.Clear();
            _approvalTools = new ToolInvocationReconciler();
        }
    }

    private static RunApprovalRecoveryContext CopyApprovalContext(RunApprovalRecoveryContext context) => JsonSerializer.Deserialize<RunApprovalRecoveryContext>(JsonSerializer.Serialize(context, JsonOptions), JsonOptions)!;
}
