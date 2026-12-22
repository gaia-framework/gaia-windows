using Gaia.Sdk.Contracts.Models.Integrations;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Integrations
{
    public interface IIntegrationsService
    {
        bool SupportsMcpManagement { get; }

        Task<string> StartProviderIntegrationAsync(string provider, IReadOnlyCollection<string> capabilities, string? accountId = null)
            => provider == "google" ? StartGoogleIntegrationAsync(capabilities, accountId) : throw new NotSupportedException();

        Task<GoogleIntegrationAccountsResponse> GetProviderAccountsAsync(string provider)
            => provider == "google" ? GetGoogleAccountsAsync() : throw new NotSupportedException();

        Task UpdateProviderAccountAsync(string provider, string accountId, IReadOnlyCollection<string> capabilities)
            => provider == "google" ? UpdateGoogleAccountAsync(accountId, capabilities) : throw new NotSupportedException();

        Task UpdateProviderCapabilitiesV2Async(string provider, string accountId, IReadOnlyCollection<string> capabilities)
            => throw new NotSupportedException();

        Task SetProviderDefaultAsync(string provider, string service, string accountId)
            => provider == "google" ? SetGoogleDefaultAsync(service, accountId) : throw new NotSupportedException();

        Task DisconnectProviderAccountAsync(string provider, string accountId)
            => provider == "google" ? DisconnectGoogleAccountAsync(accountId) : throw new NotSupportedException();

        Task<GoogleIntegrationTransaction?> CompleteProviderCallbackAsync(Uri callback) => CompleteGoogleCallbackAsync(callback);

        Task<IReadOnlyList<IntegrationCalendar>> GetProviderCalendarsAsync(string provider, string accountId) => throw new NotSupportedException();

        Task SetProviderDefaultCalendarAsync(string provider, string accountId, string calendarId) => throw new NotSupportedException();

        Task<string> StartGoogleIntegrationAsync(IReadOnlyCollection<string> capabilities, string? accountId = null);

        Task<GoogleIntegrationTransaction?> CompleteGoogleCallbackAsync(Uri callback);

        Task<GoogleIntegrationAccountsResponse> GetGoogleAccountsAsync();

        Task UpdateGoogleAccountAsync(string accountId, IReadOnlyCollection<string> enabledCapabilities);

        Task SetGoogleDefaultAsync(string service, string accountId);

        Task DisconnectGoogleAccountAsync(string accountId);

        Task<IntegrationsResponse> GetAvailableIntegrationsAsync();

        Task<IntegrationsResponse> GetUserConnectedIntegrationsAsync();

        Task<string> GetIntegrationAuthUrlAsync(string provider, string accountUsername);

        Task DisconnectIntegration(string provider, string accountUsername);

        Task SetPrimaryIntegrationAsync(string provider, string accountId);

        Task<string> GetAppInstallAuthUrlAsync(string provider);

        Task<string> GetGithubAppOAuthAuthUrlAsync();

        Task<IReadOnlyList<GithubAppInstallation>> GetGithubAppInstallationsAsync();

        Task LinkGithubAppInstallationAsync(string installationId, string accountLogin, string? accountType);
    }
}