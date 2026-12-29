using Gaia.Sdk.Integrations;
using GaiaDesktop.Services.Authentication;
using Gaia.Sdk.Contracts.Models.Integrations;
using GaiaDesktop.Shared.Models.Integrations;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Integrations;

namespace GaiaDesktop.Services.Integrations
{
    public sealed class IntegrationsService : IIntegrationsService, IDisposable
    {
        private const string GoogleProvider = "google";
        private const string MicrosoftProvider = "microsoft";
        private const string PendingStatus = "pending";

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _pendingGoogle = new(StringComparer.Ordinal);
        private readonly SemaphoreSlim _googleCallbackLock = new(1, 1);

        public async Task<string> StartGoogleIntegrationAsync(IReadOnlyCollection<string> capabilities, string? accountId = null)
        {
            if (capabilities.Count == 0 || capabilities.Any(value => !WorkspaceCapabilities.Supports(GoogleProvider, value)))
                throw new ArgumentException("Select at least one Google capability.", nameof(capabilities));

            var redirectUri = IntegrationCallback.RedirectUri;
            var result = await _integrationsClient.StartGoogleIntegrationAsync(capabilities, accountId, redirectUri);

            if (string.IsNullOrWhiteSpace(result.TransactionId) || !Uri.TryCreate(result.Url, UriKind.Absolute, out var url)
                || url.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(url.UserInfo))
                throw new InvalidOperationException("Invalid Google authorization response.");

            foreach (var pending in _pendingGoogle.Where(entry => entry.Value <= DateTimeOffset.UtcNow))
                _pendingGoogle.TryRemove(pending.Key, out _);

            _pendingGoogle[result.TransactionId] = DateTimeOffset.UtcNow.AddMinutes(10);

            return result.Url;
        }

        public async Task<GoogleIntegrationTransaction?> CompleteGoogleCallbackAsync(Uri callback)
        {
            if (!IntegrationCallback.TryGetGoogleTransaction(callback, out var transactionId))
                return null;

            await _googleCallbackLock.WaitAsync();

            try
            {
                if (!_pendingGoogle.TryGetValue(transactionId, out var expires) || expires <= DateTimeOffset.UtcNow)
                    return null;
                // Callback text is untrusted. Only the authenticated canonical lookup decides the result.
                var result = await _integrationsClient.GetGoogleTransactionAsync(transactionId);

                if (result.TransactionId != transactionId || result.Provider != GoogleProvider || result.Status is not (PendingStatus or "connected" or "failed"))
                    return null;

                if (result.Status != PendingStatus)
                    _pendingGoogle.TryRemove(transactionId, out _);

                return result;
            }
            finally
            {
                _googleCallbackLock.Release();
            }
        }

        public Task<GoogleIntegrationAccountsResponse> GetGoogleAccountsAsync() => _integrationsClient.GetGoogleAccountsAsync();

        public async Task UpdateGoogleAccountAsync(string accountId, IReadOnlyCollection<string> enabledCapabilities)
            => _ = await _integrationsClient.UpdateGoogleAccountAsync(accountId, enabledCapabilities);

        public Task SetGoogleDefaultAsync(string service, string accountId) => _integrationsClient.SetGoogleDefaultAsync(service, accountId);

        public Task DisconnectGoogleAccountAsync(string accountId) => _integrationsClient.DisconnectGoogleAccountAsync(accountId);

        public async Task<string> StartProviderIntegrationAsync(string provider, IReadOnlyCollection<string> capabilities, string? accountId = null)
        {
            if (provider == GoogleProvider)
                return await StartGoogleIntegrationAsync(capabilities, accountId);

            if (provider != MicrosoftProvider || capabilities.Count == 0 || capabilities.Any(value => !WorkspaceCapabilities.Supports(MicrosoftProvider, value)))
                throw new ArgumentException("Choose supported Microsoft access.", nameof(capabilities));

            var result = await _integrationsClient.StartProviderIntegrationAsync(provider, capabilities, accountId, IntegrationCallback.RedirectUri);

            if (string.IsNullOrWhiteSpace(result.TransactionId) || !Uri.TryCreate(result.Url, UriKind.Absolute, out var url) || url.Scheme != "https" || !string.IsNullOrEmpty(url.UserInfo))
                throw new InvalidOperationException("Invalid Microsoft authorization response.");

            foreach (var pending in _pendingGoogle.Where(entry => entry.Value <= DateTimeOffset.UtcNow))
                _pendingGoogle.TryRemove(pending.Key, out _);

            _pendingGoogle[provider + ":" + result.TransactionId] = DateTimeOffset.UtcNow.AddMinutes(10);

            return result.Url;
        }

        public async Task<GoogleIntegrationTransaction?> CompleteProviderCallbackAsync(Uri callback)
        {
            if (IntegrationCallback.TryGetGoogleTransaction(callback, out _))
                return await CompleteGoogleCallbackAsync(callback);

            if (!IntegrationCallback.TryGetProviderTransaction(callback, MicrosoftProvider, out var id))
                return null;

            await _googleCallbackLock.WaitAsync();

            try
            {
                var key = "microsoft:" + id;

                if (!_pendingGoogle.TryGetValue(key, out var expiry) || expiry <= DateTimeOffset.UtcNow)
                    return null;

                var result = await _integrationsClient.GetProviderTransactionAsync(MicrosoftProvider, id);

                if (result.Provider != MicrosoftProvider || result.TransactionId != id || result.Status is not (PendingStatus or "connected" or "failed"))
                    return null;

                if (result.Status != PendingStatus)
                    _pendingGoogle.TryRemove(key, out _);

                return result;
            }
            finally
            {
                _googleCallbackLock.Release();
            }
        }

        public Task<GoogleIntegrationAccountsResponse> GetProviderAccountsAsync(string provider) => provider == GoogleProvider ? GetGoogleAccountsAsync() : _integrationsClient.GetProviderAccountsAsync(provider);

        public Task UpdateProviderAccountAsync(string provider, string accountId, IReadOnlyCollection<string> capabilities) => provider == GoogleProvider ? UpdateGoogleAccountAsync(accountId, capabilities) : _integrationsClient.UpdateProviderAccountAsync(provider, accountId, capabilities);

        public Task UpdateProviderCapabilitiesV2Async(string provider, string accountId, IReadOnlyCollection<string> capabilities)
            => _integrationsClient.UpdateProviderCapabilitiesV2Async(provider, accountId, capabilities);

        public Task SetProviderDefaultAsync(string provider, string service, string accountId) => provider == GoogleProvider ? SetGoogleDefaultAsync(service, accountId) : _integrationsClient.SetProviderDefaultAsync(provider, service, accountId);

        public Task DisconnectProviderAccountAsync(string provider, string accountId) => provider == GoogleProvider ? DisconnectGoogleAccountAsync(accountId) : _integrationsClient.DisconnectProviderAccountAsync(provider, accountId);

        public Task<IReadOnlyList<IntegrationCalendar>> GetProviderCalendarsAsync(string provider, string accountId) => _integrationsClient.GetProviderCalendarsAsync(provider, accountId);

        public Task SetProviderDefaultCalendarAsync(string provider, string accountId, string calendarId) => _integrationsClient.SetProviderDefaultCalendarAsync(provider, accountId, calendarId);

        public void Dispose() => _googleCallbackLock.Dispose();

        private readonly IAppSettingsService _appSettingsService;
        private readonly IIntegrationsClient _integrationsClient;
        private readonly ILoggerService _loggerService;

        public bool SupportsMcpManagement { get; }

        public IntegrationsService(
            IAppSettingsService appSettingsService,
            IIntegrationsClient integrationsClient,
            ILoggerService loggerService,
            DesktopServerSelection serverSelection)
        {
            SupportsMcpManagement = serverSelection.Current != null;

            _appSettingsService = appSettingsService;
            _integrationsClient = integrationsClient;
            _loggerService = loggerService;
        }

        public async Task<IntegrationsResponse> GetAvailableIntegrationsAsync()
        {
            try
            {
                return await _integrationsClient.GetAvailableIntegrationsAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get available integrations from GAIA API.");
                throw;
            }
        }

        public async Task<IntegrationsResponse> GetUserConnectedIntegrationsAsync()
        {
            try
            {
                return await _integrationsClient.GetUserConnectedIntegrationsAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get connected integrations from GAIA API.");
                throw;
            }
        }

        public async Task<string> GetIntegrationAuthUrlAsync(string provider, string accountUsername)
        {
            var redirectUri = _appSettingsService.GetSetting("OAuthRedirectUri", "gaia://oauth-callback");

            var verifier = PkceUtil.GenerateCodeVerifier();
            var challenge = PkceUtil.GenerateCodeChallenge(verifier);

            try
            {
                var txnId = await _integrationsClient.StartIntegrationFlowAsync(provider, challenge, redirectUri);
                var oauthUrl = await _integrationsClient.GetProviderOAuthUrlAsync(provider, txnId);

                return oauthUrl;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, $"Failed to get integration auth URL for provider '{provider}'.");
                throw;
            }
        }

        public async Task DisconnectIntegration(string provider, string accountUsername)
        {
            try
            {
                await _integrationsClient.DisconnectIntegrationAsync(provider, accountUsername);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, $"Failed to disconnect integration provider '{provider}'.");
                throw;
            }
        }

        public async Task SetPrimaryIntegrationAsync(string provider, string accountId)
        {
            try
            {
                await _integrationsClient.SetPrimaryIntegrationAsync(provider, accountId);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, $"Failed to set primary integration for provider '{provider}'.");
                throw;
            }
        }

        public async Task<string> GetAppInstallAuthUrlAsync(string provider)
        {
            var redirectUri = _appSettingsService.GetSetting("AppInstallRedirectUri", "gaia://installation-callback");

            var challenge = PkceUtil.GenerateCodeChallenge(PkceUtil.GenerateCodeVerifier());

            try
            {
                var txnId = await _integrationsClient.StartAppInstallFlowAsync(provider, challenge, redirectUri);
                var installUrl = await _integrationsClient.GetAppInstallUrlAsync(provider, txnId);

                return installUrl;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, $"Failed to get app install auth URL for provider '{provider}'.");
                throw;
            }
        }

        public async Task<string> StartAppInstallFlowAsync(string provider, string challenge, string redirectUri)
        {
            try
            {
                return await _integrationsClient.StartAppInstallFlowAsync(provider, challenge, redirectUri);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, $"Failed to start app install flow for provider '{provider}'.");
                throw;
            }
        }

        public async Task<string> GetAppInstallUrlAsync(string provider, string txnId)
        {
            try
            {
                return await _integrationsClient.GetAppInstallUrlAsync(provider, txnId);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, $"Failed to get app install URL for provider '{provider}'.");
                throw;
            }
        }

        // ==========================
        // GitHub App Discovery (NEW)
        // ==========================

        public async Task<string> GetGithubAppOAuthAuthUrlAsync()
        {
            // Use same redirectUri setting as normal OAuth (keeps your deep-link handling simple).
            var redirectUri = _appSettingsService.GetSetting("OAuthRedirectUri", "gaia://oauth-callback");

            var verifier = PkceUtil.GenerateCodeVerifier();
            var challenge = PkceUtil.GenerateCodeChallenge(verifier);

            try
            {
                var txnId = await _integrationsClient.StartGithubAppOAuthFlowAsync(challenge, redirectUri);
                var oauthUrl = await _integrationsClient.GetGithubAppOAuthUrlAsync(txnId);

                return oauthUrl;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get GitHub App OAuth auth URL from GAIA API.");
                throw;
            }
        }

        public async Task<IReadOnlyList<GithubAppInstallation>> GetGithubAppInstallationsAsync()
        {
            try
            {
                return await _integrationsClient.GetGithubAppInstallationsAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get GitHub App installations from GAIA API.");
                throw;
            }
        }

        public async Task LinkGithubAppInstallationAsync(string installationId, string accountLogin, string? accountType)
        {
            try
            {
                await _integrationsClient.LinkGithubAppInstallationAsync(installationId, accountLogin, accountType);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to link GitHub App installation through GAIA API.");
                throw;
            }
        }
    }
}