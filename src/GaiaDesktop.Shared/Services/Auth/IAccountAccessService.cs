using Gaia.Sdk.Contracts.Dto.Auth;
using Gaia.Sdk.Contracts.Dto.Users;

namespace GaiaDesktop.Shared.Services.Auth;

public interface IAccountAccessService
{
    Task<IdentityLinkResult> LinkIdentityAsync(string provider, CancellationToken cancellationToken = default);
    Task AddEmailSignInMethodAsync(string email, string password, CancellationToken cancellationToken = default);
    Task UnlinkIdentityAsync(string identityId, CancellationToken cancellationToken = default);
    Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail, CancellationToken cancellationToken = default);
    Task RevokeAuthenticatorAsync(string authenticatorId, CancellationToken cancellationToken = default);
    Task EnrollPasskeyAsync(CancellationToken cancellationToken = default);
    Task<TotpStatusDto> GetTotpStatusAsync(CancellationToken cancellationToken = default);
    Task<StartTotpEnrollmentDto> StartTotpEnrollmentAsync(CancellationToken cancellationToken = default);
    Task<CompleteTotpEnrollmentDto> CompleteTotpEnrollmentAsync(string challengeToken, string code, CancellationToken cancellationToken = default);
    Task DisableTotpAsync(CancellationToken cancellationToken = default);
    Task<RegenerateTotpRecoveryCodesDto> RegenerateTotpRecoveryCodesAsync(CancellationToken cancellationToken = default);
}

public sealed record IdentityLinkResult(bool Succeeded, string? ErrorCode = null, string? Message = null)
{
    public static IdentityLinkResult Success { get; } = new(true);

    public static IdentityLinkResult Failure(string? errorCode, string message) =>
        new(false, errorCode, message);
}
