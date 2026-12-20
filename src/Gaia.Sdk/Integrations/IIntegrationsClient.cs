using Gaia.Sdk.Contracts.Models.Integrations;

namespace Gaia.Sdk.Integrations;

public interface IIntegrationsClient
{
    Task<GoogleIntegrationStartResponse> StartProviderIntegrationAsync(string provider, IReadOnlyCollection<string> capabilities, string? accountId, string redirectUri, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task<GoogleIntegrationTransaction> GetProviderTransactionAsync(string provider, string transactionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task<GoogleIntegrationAccountsResponse> GetProviderAccountsAsync(string provider, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task UpdateProviderAccountAsync(string provider, string accountId, IReadOnlyCollection<string> capabilities, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task UpdateProviderCapabilitiesV2Async(string provider, string accountId, IReadOnlyCollection<string> capabilities, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    Task SetProviderDefaultAsync(string provider, string service, string accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task DisconnectProviderAccountAsync(string provider, string accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task<IReadOnlyList<IntegrationCalendar>> GetProviderCalendarsAsync(string provider, string accountId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task SetProviderDefaultCalendarAsync(string provider, string accountId, string calendarId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task<GoogleDownloadedFile> DownloadProviderFileAsync(string provider, string id, CancellationToken cancellationToken = default) => provider == "google" ? DownloadGoogleFileAsync(id, cancellationToken) : throw new NotSupportedException();

    Task<GoogleDownloadedFile> DownloadGoogleFileAsync(string id, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Google downloads are unavailable.");

    Task<GoogleIntegrationStartResponse> StartGoogleIntegrationAsync(IReadOnlyCollection<string> capabilities, string? providerAccountId, string redirectUri, CancellationToken cancellationToken = default);

    Task<GoogleIntegrationTransaction> GetGoogleTransactionAsync(string transactionId, CancellationToken cancellationToken = default);

    Task<GoogleIntegrationAccountsResponse> GetGoogleAccountsAsync(CancellationToken cancellationToken = default);

    Task<GoogleIntegrationAccountResponse> UpdateGoogleAccountAsync(string accountId, IReadOnlyCollection<string> enabledCapabilities, CancellationToken cancellationToken = default);

    Task SetGoogleDefaultAsync(string service, string accountId, CancellationToken cancellationToken = default);

    Task DisconnectGoogleAccountAsync(string accountId, CancellationToken cancellationToken = default);

    Task<IntegrationsResponse> GetAvailableIntegrationsAsync(CancellationToken cancellationToken = default);

    Task<IntegrationsResponse> GetUserConnectedIntegrationsAsync(CancellationToken cancellationToken = default);

    Task<string> StartIntegrationFlowAsync(string provider, string challenge, string redirectUri, CancellationToken cancellationToken = default);

    Task<string> GetProviderOAuthUrlAsync(string provider, string txnId, CancellationToken cancellationToken = default);

    Task DisconnectIntegrationAsync(string provider, string accountUsername, CancellationToken cancellationToken = default);

    Task SetPrimaryIntegrationAsync(string provider, string accountId, CancellationToken cancellationToken = default);

    Task<string> StartAppInstallFlowAsync(string provider, string challenge, string redirectUri, CancellationToken cancellationToken = default);

    Task<string> GetAppInstallUrlAsync(string provider, string txnId, CancellationToken cancellationToken = default);

    Task<string> StartGithubAppOAuthFlowAsync(string challenge, string redirectUri, CancellationToken cancellationToken = default);

    Task<string> GetGithubAppOAuthUrlAsync(string txnId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GithubAppInstallation>> GetGithubAppInstallationsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GithubAppInstallation>> GetLinkedGithubAppInstallationsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GithubAppRepository>> GetGithubAppRepositoriesAsync(string installationId, CancellationToken cancellationToken = default);

    Task LinkGithubAppInstallationAsync(string installationId, string accountLogin, string? accountType, CancellationToken cancellationToken = default);
}
