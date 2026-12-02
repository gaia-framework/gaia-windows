using Gaia.Sdk.Contracts.Dto.Auth;

namespace Gaia.Sdk.Auth;

public interface IAccountAccessClient
{
    Task<AuthCapabilitiesDto> GetAuthCapabilitiesAsync(CancellationToken cancellationToken = default);
    Task<IdentityLinkStartDto> StartIdentityLinkAsync(string provider, string redirectUri, string? passkeyVerificationToken = null, CancellationToken cancellationToken = default);
    Task<HostedPasskeyAccountAccessStartDto> StartHostedPasskeyAccountAccessAsync(string action, string redirectUri, CancellationToken cancellationToken = default);
    Task<HostedPasskeyAccountAccessStartDto> StartHostedPasskeyAccountAccessAsync(string action, string redirectUri, string? nickname, CancellationToken cancellationToken);
    Task CompleteMicrosoftLinkAsync(string linkToken, string microsoftAccessToken, CancellationToken cancellationToken = default);
    Task<TotpStatusDto> GetTotpStatusAsync(CancellationToken cancellationToken = default);
    Task<StartTotpEnrollmentDto> StartTotpEnrollmentAsync(CancellationToken cancellationToken = default);
    Task<CompleteTotpEnrollmentDto> CompleteTotpEnrollmentAsync(string challengeToken, string code, CancellationToken cancellationToken = default);
    Task DisableTotpAsync(CancellationToken cancellationToken = default);
    Task DisableTotpAsync(string passkeyVerificationToken, CancellationToken cancellationToken);
    Task<RegenerateTotpRecoveryCodesDto> RegenerateTotpRecoveryCodesAsync(CancellationToken cancellationToken = default);
    Task<RegenerateTotpRecoveryCodesDto> RegenerateTotpRecoveryCodesAsync(string passkeyVerificationToken, CancellationToken cancellationToken);
}
