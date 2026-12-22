using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Services.Runs;

/// <summary>Client transport context accompanies persisted Run metadata without changing the API contract.</summary>
public sealed record RunMetadataUpdate(RunDto Run, bool? IsReconnecting = null)
{
    // A recovery read can report actual progress before any further stream event.
    public bool IsRecoverySnapshot { get; init; }

    public string? PendingApprovalId { get; init; }
}
