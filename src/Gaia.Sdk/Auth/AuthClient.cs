using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Auth;
using System.Net.Http.Json;
using System.Text.Json;

namespace Gaia.Sdk.Auth;

public sealed class AuthClient : GaiaApiClient, IAuthClient
{
    private readonly HttpClient _httpClient;
    private readonly IGaiaEndpointProvider _endpointProvider;

    public AuthClient(HttpClient httpClient, IGaiaEndpointProvider endpointProvider)
        : base(httpClient, endpointProvider)
    {
        _httpClient = httpClient;
        _endpointProvider = endpointProvider;
    }

    public async Task<OAuthAuthorizationServerMetadata> GetAuthorizationServerMetadataAsync(CancellationToken cancellationToken = default)
    {
        var apiUri = RequireTrustedEndpoint(_endpointProvider.ApiBaseUrl, "GAIA API");
        if (_endpointProvider.ConfirmedIssuer is { } issuer)
        {
            var api = apiUri.AbsoluteUri.TrimEnd('/');
            return new OAuthAuthorizationServerMetadata
            {
                Issuer = issuer,
                AuthorizationEndpoint = api + "/oauth/authorize",
                TokenEndpoint = api + "/oauth/token",
                RevocationEndpoint = api + "/oauth/revoke",
                SelfHosted = true,
            };
        }

        var metadataUri = new Uri(apiUri.GetLeftPart(UriPartial.Authority) + "/.well-known/oauth-authorization-server");
        using var response = await _httpClient.GetAsync(metadataUri, cancellationToken);
        await EnsureOAuthSuccessAsync(response, cancellationToken);
        var metadata = await response.Content.ReadFromJsonAsync<OAuthAuthorizationServerMetadata>(GaiaJson.Options, cancellationToken)
            ?? throw new InvalidOperationException("GAIA OAuth metadata was empty.");

        RequireTrustedEndpoint(metadata.Issuer, "OAuth issuer");
        RequireTrustedEndpoint(metadata.AuthorizationEndpoint, "OAuth authorization endpoint");
        RequireTrustedEndpoint(metadata.TokenEndpoint, "OAuth token endpoint");
        RequireTrustedEndpoint(metadata.RevocationEndpoint, "OAuth revocation endpoint");
        return metadata;
    }

    public Task<AuthResponseDto?> RefreshTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        return SendOAuthFormAsync(metadata => metadata.TokenEndpoint, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = "gaia-winui",
        }, cancellationToken);
    }

    public Task<AuthResponseDto?> ExchangeAuthorizationCodeAsync(string code, string redirectUri, string codeVerifier, CancellationToken cancellationToken = default)
    {
        return SendOAuthFormAsync(metadata => metadata.TokenEndpoint, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = "gaia-winui",
            ["redirect_uri"] = redirectUri,
            ["code"] = code,
            ["code_verifier"] = codeVerifier,
        }, cancellationToken);
    }

    public async Task RevokeTokenAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var metadata = await GetAuthorizationServerMetadataAsync(cancellationToken);
        using var response = await _httpClient.SendAsync(new HttpRequestMessage(HttpMethod.Post, metadata.RevocationEndpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = refreshToken,
                ["client_id"] = "gaia-winui",
            }),
        }, cancellationToken);
        await EnsureOAuthSuccessAsync(response, cancellationToken);
    }

    private async Task<AuthResponseDto?> SendOAuthFormAsync(
        Func<OAuthAuthorizationServerMetadata, string> endpointSelector,
        Dictionary<string, string> values,
        CancellationToken cancellationToken)
    {
        var metadata = await GetAuthorizationServerMetadataAsync(cancellationToken);
        using var response = await _httpClient.SendAsync(new HttpRequestMessage(HttpMethod.Post, endpointSelector(metadata))
        {
            Content = new FormUrlEncodedContent(values),
        }, cancellationToken);
        await EnsureOAuthSuccessAsync(response, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<AuthResponseDto>(json, GaiaJson.Options);
    }

    private static Uri RequireTrustedEndpoint(string value, string label)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException($"{label} must use HTTPS or loopback HTTP.");
        }

        return uri;
    }

    private static async Task EnsureOAuthSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        _ = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new GaiaApiException("GAIA OAuth request failed.", response.StatusCode);
    }
}
