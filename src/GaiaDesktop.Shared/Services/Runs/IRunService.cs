using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;

namespace GaiaDesktop.Shared.Services.Runs
{
    public interface IRunService
    {
        event EventHandler<ActiveRunRegisteredEventArgs>? ActiveRunRegistered;
        event EventHandler<RunMetadataUpdate>? RunMetadataChanged;

        Task<IReadOnlyList<RunDto>> ListConversationRunsAsync(string conversationId, CancellationToken cancellationToken = default);

        Task<RunDto> GetRunMetadataAsync(string runId, CancellationToken cancellationToken = default);

        Task<ChatResponseDto> SendMessageAsync(DefaultChatRequest chatRequest, CancellationToken cancellationToken = default);

        Task<string> SendMessageStreamAsync(DefaultChatRequest chatRequest, CancellationToken cancellationToken = default);

        Task ApproveRunApprovalAsync(string runId, string approvalRequestId, CancellationToken cancellationToken = default);

        Task RejectRunApprovalAsync(string runId, string approvalRequestId, CancellationToken cancellationToken = default);

        RunApprovalSubmissionState GetApprovalSubmissionState(string runId, string approvalRequestId);

        bool RememberApproval(RunApprovalRecoveryContext context);

        IReadOnlyList<RunApprovalRecoveryContext> GetApprovalRecoveryContexts(string conversationId);

        IReadOnlyList<string> UpdateApprovalToolState(string conversationId, string runId, MessageContentItem item, int? sequence, bool authoritative = false);

        void CompleteApprovalRecovery(string runId, string approvalRequestId, bool completed = true);

        Task<RunRecoveryResponseDto> RecoverRunApprovalAsync(string runId, string chatId, string approvalRequestId,
            int? latestSequence, CancellationToken cancellationToken = default);

        Task<bool> CancelActiveRunAsync(string chatId, CancellationToken cancellationToken = default);

        Task<string> ContinueRunStreamAsync(string runId, string chatId, CancellationToken cancellationToken = default);

        Task<ChatResponseDto?> RecoverPendingRunForConversationAsync(string chatId, CancellationToken cancellationToken = default);
    }

    public sealed class ActiveRunRegisteredEventArgs(string conversationId, string runId) : EventArgs
    {
        public string ConversationId { get; } = conversationId;
        public string RunId { get; } = runId;
    }

    public enum RunApprovalSubmissionState
    {
        None,
        Submitting,
        Uncertain,
        Approved,
        Rejected,
        Resolved,
    }
}
