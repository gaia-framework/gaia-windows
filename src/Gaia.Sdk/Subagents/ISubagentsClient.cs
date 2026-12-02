using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;

namespace Gaia.Sdk.Subagents;

public interface ISubagentsClient
{
    Task<SubagentDto> SpawnAsync(string parentRunId, SpawnSubagentRequest request, string idempotencyKey, CancellationToken cancellationToken = default);
    Task<SubagentListResponse> ListAsync(string parentRunId, string? cursor = null, int limit = 100, CancellationToken cancellationToken = default);
    Task<SubagentDto> GetAsync(string subagentId, CancellationToken cancellationToken = default);
    Task<RunDto> CreateRunAsync(string subagentId, SubagentRunRequest request, string idempotencyKey, CancellationToken cancellationToken = default);
    Task<SubagentRunsResponse> ListRunsAsync(string subagentId, string? cursor = null, int limit = 100, CancellationToken cancellationToken = default);
    Task<SubagentDto> CloseAsync(string subagentId, CancellationToken cancellationToken = default);
}
