using Gaia.Sdk.Contracts.Dto.Users;

namespace Gaia.Sdk.Users;

public interface IUsersClient
{
    Task<CurrentUserDto> GetCurrentAsync(CancellationToken cancellationToken = default);
    Task<AccountEmailChangeStatusDto> GetAccountEmailChangeStatusAsync(CancellationToken cancellationToken = default);
    Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail, CancellationToken cancellationToken = default);
    Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail, string passkeyVerificationToken, CancellationToken cancellationToken);
    Task<AccountEmailChangeStatusDto> ResendAccountEmailChangeAsync(CancellationToken cancellationToken = default);
    Task CancelAccountEmailChangeAsync(CancellationToken cancellationToken = default);
    Task AddEmailSignInMethodAsync(string email, string password, CancellationToken cancellationToken = default);
    Task UnlinkIdentityAsync(string identityId, CancellationToken cancellationToken = default);
    Task UnlinkIdentityAsync(string identityId, string passkeyVerificationToken, CancellationToken cancellationToken);
    Task RevokeAuthenticatorAsync(string authenticatorId, CancellationToken cancellationToken = default);
}
