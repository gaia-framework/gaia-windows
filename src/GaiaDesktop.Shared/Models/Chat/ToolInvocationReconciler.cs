using System.Runtime.CompilerServices;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Models.Chat;

public sealed class ToolInvocationReconciler
{
    private const string CompletedStatus = "completed";

    private readonly ConditionalWeakTable<MessageContentItem, Revision> _revisions = new();

    public bool IsTrackedInRun(MessageContentItem item, string runId) => _revisions.TryGetValue(item, out var revision) && revision.RunId == runId;

    public bool Matches(MessageContentItem original, MessageContentItem update, string? runId)
    {
        if (original.Type != "tool_invocation" || update.Type != "tool_invocation")
            return false;

        var revision = _revisions.GetOrCreateValue(original);

        if (revision.RunId != null && runId != null && revision.RunId != runId)
            return false;

        if (!string.IsNullOrEmpty(original.ToolInvocationId) && !string.IsNullOrEmpty(update.ToolInvocationId))
            return original.ToolInvocationId == update.ToolInvocationId;

        return !string.IsNullOrEmpty(update.ContentItemId) && original.ContentItemId == update.ContentItemId;
    }

    public void Track(MessageContentItem item, string? runId, int? sequence)
    {
        var revision = _revisions.GetOrCreateValue(item);
        revision.RunId ??= runId;
        revision.Sequence = Math.Max(revision.Sequence ?? 0, sequence ?? 0);
    }

    public bool Merge(
        MessageContentItem original,
        MessageContentItem update,
        string? runId,
        int? sequence)
    {
        if (!Matches(original, update, runId))
            return false;

        var revision = _revisions.GetOrCreateValue(original);

        if (sequence.HasValue && revision.Sequence.HasValue && sequence < revision.Sequence)
            return false;

        Track(original, runId, sequence);
        original.TerminalTaskStatus = update.TerminalTaskStatus;
        original.ApprovalStatusUnavailable |= update.ApprovalStatusUnavailable;

        if (!CanAdvance(original.Status, update.Status))
            return false;

        original.ToolInvocationId ??= update.ToolInvocationId;
        original.ContentItemId ??= update.ContentItemId;
        original.ToolId = string.IsNullOrWhiteSpace(update.ToolId) ? original.ToolId : update.ToolId;
        original.FunctionName = string.IsNullOrWhiteSpace(update.FunctionName) ? original.FunctionName : update.FunctionName;
        var wasCompleted = original.Status == CompletedStatus;
        original.Status = update.Status ?? original.Status;
        original.DisplayArguments = MergeDetails(original.DisplayArguments, update.DisplayArguments);
        // A completion must not promote an earlier partial display payload into a live surface.
        if (Interactive.AnswerDocument.Completed(original))
        {
            if (wasCompleted && update.Status == null)
                original.DisplayResult = original.DisplayResult;
            else if (update.Status == CompletedStatus)
                original.DisplayResult = update.DisplayResult;
            else
                original.DisplayResult = null;
            original.PendingApproval = update.PendingApproval;
        }
        else
        {
            original.DisplayResult = MergeDetails(original.DisplayResult, update.DisplayResult);
            original.PendingApproval = original.Status == "requires_approval" ? update.PendingApproval ?? original.PendingApproval : null;
        }

        original.NotifyToolInvocationChanged();

        return true;
    }

    private static JsonElement? MergeDetails(JsonElement? original, JsonElement? update) => update.HasValue && update.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? update : original;

    private static bool CanAdvance(string? current, string? next)
    {
        if (next == null || current == next)
            return true;

        if (next == "cancelled" && current is not ("started" or "requires_approval" or "approved"))
            return false;

        if (current is CompletedStatus or "failed" or "rejected" or "denied" or "cancelled")
            return false;

        if (current is "approved" or "executing" && next is "rejected" or "denied")
            return false;

        return Rank(next) >= Rank(current);
    }

    private static int Rank(string? status) => status switch
    {
        "started" => 1,
        "requires_approval" => 2,
        "approved" => 3,
        "executing" => 4,
        CompletedStatus or "failed" or "rejected" or "denied" or "cancelled" => 5,
        _ => 0,
    };

    private sealed class Revision
    {
        public string? RunId { get; set; }

        public int? Sequence { get; set; }
    }
}
