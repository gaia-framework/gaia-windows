using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Services.Runs;

public sealed record RunApprovalRecoveryContext(
    string ConversationId,
    string RunId,
    PendingRunApprovalDto Approval,
    int? LatestSequence,
    List<MessageContentItem> ToolInvocations,
    int MessageIndex,
    bool RecoveryCompleted = false,
    int? LatestToolSequence = null);
