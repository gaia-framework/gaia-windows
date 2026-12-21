using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Models.Chat;

public static class ToolApprovalEnvelopePolicy
{
    public static string? Error(PendingRunApprovalDto? approval)
    {
        if (approval?.GatedToolCalls is not { Count: > 0 } calls
            || calls.Any(call => call == null || string.IsNullOrWhiteSpace(call.ToolName)
                || call.ToolName != call.ToolName.Trim()))
            return "The tool approval details are missing or contain an invalid tool identity. Reject this request and ask for a new approval.";

        if (calls.Any(call => call.ToolName is "prepare_desk_item" or "prepare_desk_mail" or "prepare_desk_action"))
            return "Review contacts, email and file changes in Desk. This tool cannot approve a change.";

        return null;
    }
}
