using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Users;

namespace Gaia.Sdk.Users;

public sealed class UsersClient : GaiaApiClient, IUsersClient
{
    private const string EmailChangePath = "/users/me/account-email-change";

    public UsersClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public Task<CurrentUserDto> GetCurrentAsync(CancellationToken cancellationToken = default) =>
        GetJsonAsync<CurrentUserDto>("/users/me", cancellationToken);

    public Task<AccountEmailChangeStatusDto> GetAccountEmailChangeStatusAsync(CancellationToken cancellationToken = default) =>
        GetJsonAsync<AccountEmailChangeStatusDto>(EmailChangePath, cancellationToken);

    public Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail, CancellationToken cancellationToken = default) =>
        SendJsonAsync<AccountEmailChangeStatusDto>(HttpMethod.Post, EmailChangePath, new RequestAccountEmailChangeDto(newEmail), cancellationToken);

    public Task<AccountEmailChangeStatusDto> ResendAccountEmailChangeAsync(CancellationToken cancellationToken = default) =>
        SendJsonAsync<AccountEmailChangeStatusDto>(HttpMethod.Post, "/users/me/account-email-change/resend", new { }, cancellationToken);

    public Task CancelAccountEmailChangeAsync(CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, EmailChangePath, cancellationToken: cancellationToken);

    public Task AddEmailSignInMethodAsync(string email, string password, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Post, "/users/me/email-sign-in-method", new { email, password }, cancellationToken);

    public Task UnlinkIdentityAsync(string identityId, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, $"/users/me/identities/{Uri.EscapeDataString(identityId)}", cancellationToken: cancellationToken);

    public async Task UnlinkIdentityAsync(string identityId, string passkeyVerificationToken, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(token =>
        {
            var request = CreateJsonRequest(HttpMethod.Delete, $"/users/me/identities/{Uri.EscapeDataString(identityId)}", null, token);
            request.Headers.Add("x-passkey-verification-token", passkeyVerificationToken);
            return request;
        }, cancellationToken);
    }

    public Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail, string passkeyVerificationToken, CancellationToken cancellationToken) =>
        SendJsonAsync<AccountEmailChangeStatusDto>(HttpMethod.Post, EmailChangePath, new { newEmail, passkeyVerificationToken }, cancellationToken);

    public Task RevokeAuthenticatorAsync(string authenticatorId, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, $"/users/me/authenticators/{Uri.EscapeDataString(authenticatorId)}", cancellationToken: cancellationToken);
}
