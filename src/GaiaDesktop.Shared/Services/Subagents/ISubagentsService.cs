using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Contracts.Models.Chat;

namespace GaiaDesktop.Shared.Services.Subagents;

public sealed record SubagentActivity(RunDto ParentRun, IReadOnlyList<SubagentDto> Workers)
{
    public TeamSummary? Team { get; init; }

    public bool TeamMode { get; init; }
}
public sealed record SubagentDetail(SubagentDto Worker, IReadOnlyList<RunDto> Runs, IReadOnlyList<ChatMessage> Messages, RunRecoveryResponseDto? Recovery);

public sealed record SubagentFollowUpOperation(string Text, string Key, string? ParentRunId = null);

public interface ISubagentsService
{
    Task<bool> SupportsAgentTeamsAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);

    SubagentFollowUpOperation? GetPendingFollowUp(string id) => null;
    Task<string?> GetActiveParentRunIdAsync(string conversationId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    Task<SubagentActivity> GetActivityAsync(string conversationId, string parentRunId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Live subagent activity is unavailable.");
    Task<IReadOnlyList<SubagentActivity>> ListActivitiesAsync(string conversationId, CancellationToken cancellationToken = default);
    Task<SubagentDetail> GetDetailAsync(string id, CancellationToken cancellationToken = default);
    Task<RunDto> FollowUpAsync(string id, string text, string idempotencyKey, CancellationToken cancellationToken = default);
    Task<RunDto> FollowUpForParentAsync(string id, string text, string idempotencyKey, string parentRunId, CancellationToken cancellationToken = default) =>
        FollowUpAsync(id, text, idempotencyKey, cancellationToken);
    Task StopAsync(string runId, CancellationToken cancellationToken = default);
    Task<SubagentDto> CloseAsync(string id, CancellationToken cancellationToken = default);
    Task DecideApprovalAsync(string runId, string conversationId, string approvalRequestId, bool approve, CancellationToken cancellationToken = default);
    Task WatchRunAsync(string runId, int afterSequence, Func<Task> changed, CancellationToken cancellationToken = default);
}
