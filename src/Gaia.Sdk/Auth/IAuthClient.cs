using Gaia.Sdk.Contracts.Dto.Auth;

namespace Gaia.Sdk.Auth;

public interface IAuthClient
{
    Task<OAuthAuthorizationServerMetadata> GetAuthorizationServerMetadataAsync(CancellationToken cancellationToken = default);

    Task<AuthResponseDto?> ExchangeAuthorizationCodeAsync(string code, string redirectUri, string codeVerifier, CancellationToken cancellationToken = default);

    Task<AuthResponseDto?> RefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default);

    Task RevokeTokenAsync(string refreshToken, CancellationToken cancellationToken = default);
}
