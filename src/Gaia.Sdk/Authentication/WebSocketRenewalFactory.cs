using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Authentication;

public sealed class WebSocketRenewalFactory : GaiaApiClient
{
    private readonly IGaiaTokenProvider tokens;
    private readonly IGaiaAuthRefreshHandler refresh;

    public WebSocketRenewalFactory(
        HttpClient http,
        IGaiaEndpointProvider endpoint,
        IGaiaTokenProvider tokens,
        IGaiaAuthRefreshHandler refresh) : base(http, endpoint, tokens, refresh)
    {
        this.tokens = tokens;
        this.refresh = refresh;
    }

    public long Generation => (tokens as IGaiaAuthorizationNotifications)?.AuthorizationGeneration ?? 0;

    public WebSocketRenewalClient Create(
        Func<object, CancellationToken, Task> send,
        Action failed,
        string? upgradedToken,
        long generation)
    {
        var authorizedToken = upgradedToken;
        async Task<WebSocketRenewalClient.Grant> Exchange(string challenge, CancellationToken cancellation)
        {
            if (Generation != generation)
                throw new UnauthorizedAccessException("Authorization session changed.");

            if (tokens.GetAccessToken() == authorizedToken)
                await refresh.RefreshTokenAsync(cancellation);

            if (Generation != generation)
                throw new UnauthorizedAccessException("Authorization session changed.");

            var response = await SendJsonAsync<JsonElement>(HttpMethod.Post, "/auth/websocket/renewal", new { challenge }, cancellation);

            if (Generation != generation)
                throw new UnauthorizedAccessException("Authorization session changed.");

            authorizedToken = tokens.GetAccessToken();

            return new()
            {
                Proof = response.GetProperty("grant").GetString()!,
                ExpiresAt = response.GetProperty("expiresAt").GetInt64()
            };
        }

        return new(Exchange, send, failed, tokens as IGaiaAuthorizationNotifications, generation);
    }
}
