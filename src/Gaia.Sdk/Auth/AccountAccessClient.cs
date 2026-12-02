using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Auth;
using System.Net.Http.Headers;

namespace Gaia.Sdk.Auth;

public sealed class AccountAccessClient : GaiaApiClient, IAccountAccessClient
{
    private readonly HttpClient _httpClient;

    public AccountAccessClient(HttpClient httpClient, IGaiaEndpointProvider endpointProvider, IGaiaTokenProvider tokenProvider, IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
        _httpClient = httpClient;
    }

    public Task<AuthCapabilitiesDto> GetAuthCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        GetJsonAsync<AuthCapabilitiesDto>("/auth/capabilities", cancellationToken);

    public Task<IdentityLinkStartDto> StartIdentityLinkAsync(string provider, string redirectUri, string? passkeyVerificationToken = null, CancellationToken cancellationToken = default)
    {
        var body = new Dictionary<string, object>
        {
            ["provider"] = provider,
        };
        if (!string.IsNullOrWhiteSpace(redirectUri))
        {
            body["redirectUri"] = redirectUri;
        }
        if (!string.IsNullOrWhiteSpace(passkeyVerificationToken))
        {
            body["passkeyVerificationToken"] = passkeyVerificationToken;
        }

        return SendJsonAsync<IdentityLinkStartDto>(HttpMethod.Post, "/auth/link-tokens", body, cancellationToken);
    }

    public Task<HostedPasskeyAccountAccessStartDto> StartHostedPasskeyAccountAccessAsync(string action, string redirectUri, CancellationToken cancellationToken = default) =>
        StartHostedPasskeyAccountAccessAsync(action, redirectUri, null, cancellationToken);

    public Task<HostedPasskeyAccountAccessStartDto> StartHostedPasskeyAccountAccessAsync(string action, string redirectUri, string? nickname, CancellationToken cancellationToken) =>
        SendJsonAsync<HostedPasskeyAccountAccessStartDto>(HttpMethod.Post, "/auth/passkeys/account-access/actions", new { action, redirectUri, nickname }, cancellationToken);

    public async Task CompleteMicrosoftLinkAsync(string linkToken, string microsoftAccessToken, CancellationToken cancellationToken = default)
    {
        using var request = CreateJsonRequest(HttpMethod.Post, "/auth/link/msentra/verify", new { linkToken }, null);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", microsoftAccessToken);
        using var response = await _httpClient.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<TotpStatusDto> GetTotpStatusAsync(CancellationToken cancellationToken = default) =>
        GetJsonAsync<TotpStatusDto>("/auth/totp/status", cancellationToken);

    public Task<StartTotpEnrollmentDto> StartTotpEnrollmentAsync(CancellationToken cancellationToken = default) =>
        SendJsonAsync<StartTotpEnrollmentDto>(HttpMethod.Post, "/auth/totp/enrollment/start", null, cancellationToken);

    public Task<CompleteTotpEnrollmentDto> CompleteTotpEnrollmentAsync(string challengeToken, string code, CancellationToken cancellationToken = default) =>
        SendJsonAsync<CompleteTotpEnrollmentDto>(HttpMethod.Post, "/auth/totp/enrollment/complete", new { challengeToken, code }, cancellationToken);

    public Task DisableTotpAsync(CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, "/auth/totp", cancellationToken: cancellationToken);

    public async Task DisableTotpAsync(string passkeyVerificationToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(token =>
        {
            var request = CreateJsonRequest(HttpMethod.Delete, "/auth/totp", null, token);
            request.Headers.Add("x-passkey-verification-token", passkeyVerificationToken);
            return request;
        }, cancellationToken);
    }

    public Task<RegenerateTotpRecoveryCodesDto> RegenerateTotpRecoveryCodesAsync(string passkeyVerificationToken, CancellationToken cancellationToken) =>
        SendJsonAsync<RegenerateTotpRecoveryCodesDto>(HttpMethod.Post, "/auth/totp/recovery-codes/regenerate", new { passkeyVerificationToken }, cancellationToken);

    public Task<RegenerateTotpRecoveryCodesDto> RegenerateTotpRecoveryCodesAsync(CancellationToken cancellationToken = default) =>
        SendJsonAsync<RegenerateTotpRecoveryCodesDto>(HttpMethod.Post, "/auth/totp/recovery-codes/regenerate", new { }, cancellationToken);
}
