
using Gaia.Sdk.Contracts.Dto.Auth;
using Gaia.Sdk.Contracts.Dto.Users;

namespace GaiaDesktop.Shared.Services.Auth
{
    public interface IAuthService
    {
        Task InitializeAsync();
        Task<string> SignInAsync(InteractiveLoginMethod? loginMethod = null);
        void CancelSignIn();
        Task<string> RefreshTokenAsync();
        Task<IReadOnlyList<AuthorizationSessionDto>> ListAuthorizationSessionsAsync();
        Task RevokeAuthorizationSessionAsync(string sessionId);
        Task<int> RevokeOtherAuthorizationSessionsAsync();
        Task<int> RevokeAllAuthorizationSessionsAsync();
        Task<CurrentUserDto> GetCurrentUserAsync();
        Task<AccountEmailChangeStatusDto> GetAccountEmailChangeStatusAsync();
        Task<AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail);
        Task<AccountEmailChangeStatusDto> ResendAccountEmailChangeAsync();
        Task CancelAccountEmailChangeAsync();
        Task LogoutAsync();
    }
}
