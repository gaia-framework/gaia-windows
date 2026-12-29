using Gaia.Sdk.Auth;
using Gaia.Sdk.Core;
using Gaia.Sdk.Users;
using Gaia.Sdk.Contracts.Dto.Auth;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.Authentication;
using Gaia.Sdk.Contracts.Services.Common;
using System.Net;

namespace GaiaDesktop.Services.Authentication
{
    public sealed class AuthService : IAuthService, IDisposable
    {
        private readonly OAuthDesktopLoginService _browserLoginService;
        private readonly ITokenStorageService _tokenStorageService;
        private readonly IAuthClient _authClient;
        private readonly AuthorizationState _authorization;
        private readonly IGaiaAuthRefreshHandler _refreshHandler;
        private readonly IAuthorizationSessionsClient _authorizationSessionsClient;
        private readonly IAccountAccessService _accountAccess;
        private readonly IUsersClient _usersClient;
        private readonly ILoggerService _loggerService;
        private readonly System.Threading.Lock _refreshLoopSync = new();
        private CancellationTokenSource? _tokenRefreshCts;
        private Task? _tokenRefreshLoopTask;
        private bool _disposed;

        public AuthService(
            OAuthDesktopLoginService browserLoginService,
            ITokenStorageService tokenStorageService,
            IAuthClient authClient,
            IGaiaAuthRefreshHandler refreshHandler,
            IAuthorizationSessionsClient authorizationSessionsClient,
            IUsersClient usersClient,
            ILoggerService loggerService,
            AuthorizationState authorization,
            IAccountAccessService accountAccess)
        {
            _browserLoginService = browserLoginService;
            _tokenStorageService = tokenStorageService;
            _authClient = authClient;
            _refreshHandler = refreshHandler;
            _authorizationSessionsClient = authorizationSessionsClient;
            _usersClient = usersClient;
            _accountAccess = accountAccess;
            _loggerService = loggerService;
            _authorization = authorization;
        }

        public async Task InitializeAsync()
        {
            var refreshToken = _tokenStorageService.GetRefreshToken();

            if (string.IsNullOrWhiteSpace(refreshToken))
            {
                _loggerService.Debug("No stored refresh token found.");

                return;
            }

            var hasAccessToken = !string.IsNullOrWhiteSpace(_tokenStorageService.GetToken());
            var isExpired = _tokenStorageService.IsTokenExpired();
            var isCloseToExpiry = _tokenStorageService.IsCloseToExpiry();

            if (!hasAccessToken || isExpired || isCloseToExpiry)
            {
                var refreshedToken = await RefreshTokenAsync();

                if (string.IsNullOrEmpty(refreshedToken))
                {
                    _loggerService.Warn("Failed to refresh token during authentication initialization.");

                    return;
                }
            }

            StartTokenRefreshLoop();
        }

        private void StartTokenRefreshLoop()
        {
            lock (_refreshLoopSync)
            {
                if (_tokenRefreshLoopTask is { IsCompleted: false })
                    return;

                _tokenRefreshCts?.Dispose();
                _tokenRefreshCts = new CancellationTokenSource();
                _tokenRefreshLoopTask = RunTokenRefreshLoopAsync(_tokenRefreshCts.Token);
            }
        }

        private async Task RunTokenRefreshLoopAsync(CancellationToken token)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));

            try
            {
                while (await timer.WaitForNextTickAsync(token))
                {
                    await CheckAndRefreshTokenAsync();
                }
            }
            catch (OperationCanceledException)
            {
                _loggerService.Debug("Token refresh loop stopped.");
            }
        }

        private async Task CheckAndRefreshTokenAsync()
        {
            if (string.IsNullOrWhiteSpace(_tokenStorageService.GetRefreshToken()))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(_tokenStorageService.GetToken()) || _tokenStorageService.IsCloseToExpiry())
            {
                await RefreshTokenAsync();
            }
        }

        public void StopTokenRefreshLoop()
        {
            lock (_refreshLoopSync)
            {
                _tokenRefreshCts?.Cancel();
            }
        }

        public async Task<string> SignInAsync(InteractiveLoginMethod? loginMethod = null)
        {
            var attempt = _authorization.BeginSignIn();

            try
            {
                return Persist(attempt, await _browserLoginService.SignInAsync(loginMethod));
            }
            catch (GaiaApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest || ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                _loggerService.Error(ex, $"Backend authentication failed. Status Code: {ex.StatusCode}");

                return string.Empty;
            }
            catch (Exception ex) when (ex is not InvalidDataException and not TimeoutException)
            {
                _loggerService.Error(ex, "GAIA sign-in failed.");

                return string.Empty;
            }
        }

        public async Task<string> RefreshTokenAsync()
        {
            return await _refreshHandler.RefreshTokenAsync() ?? string.Empty;
        }

        public void CancelSignIn()
        {
            _authorization.CancelSignIn();
            _browserLoginService.CancelSignIn();
        }

        public async Task LogoutAsync()
        {
            StopTokenRefreshLoop();
            CancelSignIn();

            // Local authority ends before waiting for revocation; late refresh cannot restore it.
            var refreshToken = _authorization.Clear();

            try
            {
                if (!string.IsNullOrWhiteSpace(refreshToken))
                    await _authClient.RevokeTokenAsync(refreshToken);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Remote logout revocation was not confirmed.");
            }
        }

        public Task<IReadOnlyList<Gaia.Sdk.Contracts.Dto.Auth.AuthorizationSessionDto>> ListAuthorizationSessionsAsync() => _authorizationSessionsClient.ListAsync();

        public Task RevokeAuthorizationSessionAsync(string sessionId) => _authorizationSessionsClient.RevokeAsync(sessionId);

        public Task<int> RevokeOtherAuthorizationSessionsAsync() => _authorizationSessionsClient.RevokeOthersAsync();

        public Task<int> RevokeAllAuthorizationSessionsAsync() => _authorizationSessionsClient.RevokeAllAsync();

        public Task<Gaia.Sdk.Contracts.Dto.Users.CurrentUserDto> GetCurrentUserAsync() => _usersClient.GetCurrentAsync();

        public Task<Gaia.Sdk.Contracts.Dto.Users.AccountEmailChangeStatusDto> GetAccountEmailChangeStatusAsync() => _usersClient.GetAccountEmailChangeStatusAsync();

        public Task<Gaia.Sdk.Contracts.Dto.Users.AccountEmailChangeStatusDto> RequestAccountEmailChangeAsync(string newEmail) => _accountAccess.RequestAccountEmailChangeAsync(newEmail);

        public Task<Gaia.Sdk.Contracts.Dto.Users.AccountEmailChangeStatusDto> ResendAccountEmailChangeAsync() => _usersClient.ResendAccountEmailChangeAsync();

        public Task CancelAccountEmailChangeAsync() => _usersClient.CancelAccountEmailChangeAsync();

        private string Persist(long attempt, Gaia.Sdk.Contracts.Dto.Auth.AuthResponseDto? authResponse)
        {
            if (authResponse == null || string.IsNullOrWhiteSpace(authResponse.AccessToken))
                return string.Empty;

            if (!_authorization.CommitSignIn(attempt, authResponse))
                return string.Empty;

            StartTokenRefreshLoop();

            return authResponse.AccessToken;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            lock (_refreshLoopSync)
            {
                _tokenRefreshCts?.Cancel();
                _tokenRefreshCts?.Dispose();
                _tokenRefreshCts = null;
            }

            GC.SuppressFinalize(this);
        }
    }
}
