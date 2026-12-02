using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Auth;

namespace Gaia.Sdk.Auth;

public sealed class AuthorizationSessionsClient : GaiaApiClient, IAuthorizationSessionsClient
{
    public AuthorizationSessionsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public async Task<IReadOnlyList<AuthorizationSessionDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetJsonAsync<AuthorizationSessionsResponseDto>("/auth/sessions", cancellationToken);
        return response.Sessions;
    }

    public Task RevokeAsync(string sessionId, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, $"/auth/sessions/{Uri.EscapeDataString(sessionId)}", cancellationToken: cancellationToken);

    public async Task<int> RevokeOthersAsync(CancellationToken cancellationToken = default) =>
        (await SendJsonAsync<AuthorizationSessionsRevokedDto>(HttpMethod.Post, "/auth/sessions/revoke-others", new { }, cancellationToken)).Revoked;

    public async Task<int> RevokeAllAsync(CancellationToken cancellationToken = default) =>
        (await SendJsonAsync<AuthorizationSessionsRevokedDto>(HttpMethod.Post, "/auth/sessions/revoke-all", new { }, cancellationToken)).Revoked;
}
