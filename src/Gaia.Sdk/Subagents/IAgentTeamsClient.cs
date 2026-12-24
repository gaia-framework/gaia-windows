using Gaia.Sdk.Contracts.Dto.Subagents;

namespace Gaia.Sdk.Subagents;

public interface IAgentTeamsClient
{
    Task<TeamCapabilities?> GetCapabilitiesAsync(CancellationToken cancellationToken = default);

    Task<TeamPreset> CreatePresetAsync(string name, IReadOnlyList<TeamRole> roles, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<TeamPreset> CreateTemplateAsync(TeamPreset preset, string idempotencyKey, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This client does not support team templates.");

    Task<TeamPreset> UpdatePresetAsync(TeamPreset preset, string idempotencyKey, CancellationToken cancellationToken = default);

    Task DeletePresetAsync(string presetId, int expectedRevision, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<TeamBoard> GetBoardAsync(string parentRunId, CancellationToken cancellationToken = default);

    Task<TeamTask> GetTaskAsync(string parentRunId, string key, CancellationToken cancellationToken = default);

    Task<TeamEvents> GetEventsAsync(string parentRunId, int after = 0, int limit = 50, CancellationToken cancellationToken = default);

    Task<TeamBoard> PlanAsync(string parentRunId, TeamPlan plan, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<TeamBoard> EditAsync(string parentRunId, TeamEdit edit, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<TeamAssignmentReceipt> AssignAsync(string parentRunId, string key, TeamAssignment assignment, string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<TeamBoard> DecideAsync(string parentRunId, string key, TeamDecision decision, string idempotencyKey,
        CancellationToken cancellationToken = default);
}
