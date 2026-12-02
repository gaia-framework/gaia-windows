using Gaia.Sdk.Contracts.Dto.Auth;

namespace Gaia.Sdk.Auth;

public interface IAuthorizationSessionsClient
{
    Task<IReadOnlyList<AuthorizationSessionDto>> ListAsync(CancellationToken cancellationToken = default);
    Task RevokeAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<int> RevokeOthersAsync(CancellationToken cancellationToken = default);
    Task<int> RevokeAllAsync(CancellationToken cancellationToken = default);
}
