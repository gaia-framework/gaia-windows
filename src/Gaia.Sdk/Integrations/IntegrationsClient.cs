using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Integrations;
using System.Text.Json;

namespace Gaia.Sdk.Integrations;

public sealed class IntegrationsClient : GaiaApiClient, IIntegrationsClient
{
    public IntegrationsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public Task<GoogleDownloadedFile> DownloadGoogleFileAsync(string id, CancellationToken cancellationToken = default) => DownloadProviderFileAsync("google", id, cancellationToken);

    public async Task<GoogleDownloadedFile> DownloadProviderFileAsync(string provider, string id, CancellationToken cancellationToken = default)
    {
        var path = ProviderPath(provider) + "/downloads/" + id;

        if ((provider == "google" ? GoogleDownloadLink.ParseId(path) : GoogleDownloadLink.ParseMicrosoftId(path)) != id)
            throw new ArgumentException("Invalid Google download.", nameof(id));

        using var response = await SendDownloadAsync(token => CreateJsonRequest(HttpMethod.Get, path, null, token), cancellationToken);

        if (response.Content.Headers.ContentLength > GoogleDownloadLink.MaximumBytes)
            throw new InvalidOperationException("Google download exceeds 10 MiB.");

        var name = GoogleDownloadLink.SafeFileName(response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[32 * 1024];

        while (true)
        {
            var count = await input.ReadAsync(buffer, cancellationToken);

            if (count == 0)
                break;

            if (output.Length + count > GoogleDownloadLink.MaximumBytes)
                throw new InvalidOperationException("Google download exceeds 10 MiB.");

            output.Write(buffer, 0, count);
        }

        cancellationToken.ThrowIfCancellationRequested();

        return new GoogleDownloadedFile(name, output.ToArray());
    }

    private static string ProviderPath(string provider)
        => provider is "google" or "microsoft" ? "/integrations/" + provider : throw new ArgumentOutOfRangeException(nameof(provider));

    public Task<GoogleIntegrationStartResponse> StartProviderIntegrationAsync(string provider, IReadOnlyCollection<string> capabilities, string? accountId, string redirectUri, CancellationToken cancellationToken = default)
        => SendGoogleJsonAsync<GoogleIntegrationStartResponse>(HttpMethod.Post, ProviderPath(provider) + "/oauth/start", new
        {
            capabilities,
            providerAccountId = accountId,
            redirectUri
        }, cancellationToken);

    public Task<GoogleIntegrationTransaction> GetProviderTransactionAsync(string provider, string transactionId, CancellationToken cancellationToken = default)
        => GetJsonAsync<GoogleIntegrationTransaction>(ProviderPath(provider) + "/oauth/transactions/" + Uri.EscapeDataString(transactionId), cancellationToken);

    public Task<GoogleIntegrationAccountsResponse> GetProviderAccountsAsync(string provider, CancellationToken cancellationToken = default)
        => GetJsonAsync<GoogleIntegrationAccountsResponse>(ProviderPath(provider) + "/accounts", cancellationToken);

    public Task UpdateProviderAccountAsync(string provider, string accountId, IReadOnlyCollection<string> capabilities, CancellationToken cancellationToken = default)
        => SendForSuccessAsync(HttpMethod.Patch, ProviderPath(provider) + "/accounts/" + Uri.EscapeDataString(accountId), new
        {
            enabledCapabilities = capabilities
        }, cancellationToken);

    public Task UpdateProviderCapabilitiesV2Async(
        string provider, string accountId, IReadOnlyCollection<string> capabilities, CancellationToken cancellationToken = default)
        => SendForSuccessAsync(HttpMethod.Patch, ProviderPath(provider) + "/accounts/" + Uri.EscapeDataString(accountId), new
        {
            enabledCapabilities = capabilities,
            capabilityVersion = 2
        }, cancellationToken);

    public Task SetProviderDefaultAsync(string provider, string service, string accountId, CancellationToken cancellationToken = default)
    {
        if (!(provider == "google" ? new[] { "gmail", "drive", "calendar", "contacts" } : new[] { "outlook", "onedrive", "calendar", "contacts" }).Contains(service))
            throw new ArgumentOutOfRangeException(nameof(service));

        return SendForSuccessAsync(HttpMethod.Put, ProviderPath(provider) + "/defaults/" + service, new
        {
            providerAccountId = accountId
        }, cancellationToken);
    }

    public Task DisconnectProviderAccountAsync(string provider, string accountId, CancellationToken cancellationToken = default)
        => SendForSuccessAsync(HttpMethod.Delete, ProviderPath(provider) + "/accounts/" + Uri.EscapeDataString(accountId), cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<IntegrationCalendar>> GetProviderCalendarsAsync(string provider, string accountId, CancellationToken cancellationToken = default)
    {
        var calendars = new List<IntegrationCalendar>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? pageToken = null;

        do
        {
            var page = await GetJsonAsync<IntegrationCalendarsResponse>(ProviderPath(provider) + "/accounts/" + Uri.EscapeDataString(accountId) + "/calendars" + (pageToken == null ? "" : "?pageToken=" + Uri.EscapeDataString(pageToken)), cancellationToken);

            calendars.AddRange(page.Calendars);
            pageToken = string.IsNullOrWhiteSpace(page.NextPageToken) ? null : page.NextPageToken;

            if (pageToken != null && !seen.Add(pageToken))
                throw new InvalidOperationException("Repeated calendar page.");
        } while (pageToken != null);

        return calendars.DistinctBy(item => item.Id).ToList();
    }

    public Task SetProviderDefaultCalendarAsync(string provider, string accountId, string calendarId, CancellationToken cancellationToken = default)
        => SendForSuccessAsync(HttpMethod.Put, ProviderPath(provider) + "/accounts/" + Uri.EscapeDataString(accountId) + "/default-calendar", new
        {
            calendarId
        }, cancellationToken);

    public Task<GoogleIntegrationStartResponse> StartGoogleIntegrationAsync(IReadOnlyCollection<string> capabilities, string? providerAccountId, string redirectUri, CancellationToken cancellationToken = default)
        => SendGoogleJsonAsync<GoogleIntegrationStartResponse>(HttpMethod.Post, "/integrations/google/oauth/start", new
        {
            capabilities,
            providerAccountId,
            redirectUri
        }, cancellationToken);

    public Task<GoogleIntegrationTransaction> GetGoogleTransactionAsync(string transactionId, CancellationToken cancellationToken = default)
        => GetJsonAsync<GoogleIntegrationTransaction>($"/integrations/google/oauth/transactions/{Uri.EscapeDataString(transactionId)}", cancellationToken);

    public Task<GoogleIntegrationAccountsResponse> GetGoogleAccountsAsync(CancellationToken cancellationToken = default)
        => GetJsonAsync<GoogleIntegrationAccountsResponse>("/integrations/google/accounts", cancellationToken);

    public Task<GoogleIntegrationAccountResponse> UpdateGoogleAccountAsync(string accountId, IReadOnlyCollection<string> enabledCapabilities, CancellationToken cancellationToken = default)
        => SendGoogleJsonAsync<GoogleIntegrationAccountResponse>(HttpMethod.Patch, $"/integrations/google/accounts/{Uri.EscapeDataString(accountId)}", new
        {
            enabledCapabilities
        }, cancellationToken);

    public Task SetGoogleDefaultAsync(string service, string accountId, CancellationToken cancellationToken = default)
    {
        if (service is not ("gmail" or "drive" or "calendar" or "contacts"))
            throw new ArgumentOutOfRangeException(nameof(service));

        return SendForSuccessAsync(HttpMethod.Put, $"/integrations/google/defaults/{service}", new
        {
            providerAccountId = accountId
        }, cancellationToken);
    }

    public Task DisconnectGoogleAccountAsync(string accountId, CancellationToken cancellationToken = default)
        => SendForSuccessAsync(HttpMethod.Delete, $"/integrations/google/accounts/{Uri.EscapeDataString(accountId)}", cancellationToken: cancellationToken);

    private async Task<T> SendGoogleJsonAsync<T>(HttpMethod method, string path, object body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(token => CreateJsonRequest(method, path, body, token), cancellationToken);

        return await JsonSerializer.DeserializeAsync<T>(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Missing integration response.");
    }

    public Task<IntegrationsResponse> GetAvailableIntegrationsAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<IntegrationsResponse>("/integrations", cancellationToken);
    }

    public Task<IntegrationsResponse> GetUserConnectedIntegrationsAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<IntegrationsResponse>("/integrations/connected", cancellationToken);
    }

    public async Task<string> StartIntegrationFlowAsync(string provider, string challenge, string redirectUri, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            provider,
            challenge,
            redirectUri
        };
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Post, "/integrations/oauth/start", body, token), cancellationToken);

        return await ReadStringPropertyAsync(response, "txnId", cancellationToken);
    }

    public async Task<string> GetProviderOAuthUrlAsync(string provider, string txnId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Get, $"/integrations/{Uri.EscapeDataString(provider)}/oauth/url?txnId={Uri.EscapeDataString(txnId)}", null, token), cancellationToken);

        return await ReadStringPropertyAsync(response, "oauthUrl", cancellationToken);
    }

    public Task DisconnectIntegrationAsync(string provider, string accountUsername, CancellationToken cancellationToken = default)
    {
        var path = $"/integrations/{Uri.EscapeDataString(provider)}";

        if (!string.IsNullOrEmpty(accountUsername))
        {
            path += $"?accountUsername={Uri.EscapeDataString(accountUsername)}";
        }

        return SendForSuccessAsync(HttpMethod.Delete, path, cancellationToken: cancellationToken);
    }

    public Task SetPrimaryIntegrationAsync(string provider, string accountId, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Patch, $"/integrations/{Uri.EscapeDataString(provider)}/{Uri.EscapeDataString(accountId)}/primary", cancellationToken: cancellationToken);
    }

    public async Task<string> StartAppInstallFlowAsync(string provider, string challenge, string redirectUri, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            challenge,
            redirectUri
        };
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Post, $"/integrations/{Uri.EscapeDataString(provider)}/app/start", body, token), cancellationToken);

        return await ReadStringPropertyAsync(response, "txnId", cancellationToken);
    }

    public async Task<string> GetAppInstallUrlAsync(string provider, string txnId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Get, $"/integrations/{Uri.EscapeDataString(provider)}/app/url?txnId={Uri.EscapeDataString(txnId)}", null, token), cancellationToken);

        return await ReadStringPropertyAsync(response, "installUrl", cancellationToken);
    }

    public async Task<string> StartGithubAppOAuthFlowAsync(string challenge, string redirectUri, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            challenge,
            redirectUri
        };
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Post, "/integrations/github/app/oauth/start", body, token), cancellationToken);

        return await ReadStringPropertyAsync(response, "txnId", cancellationToken);
    }

    public async Task<string> GetGithubAppOAuthUrlAsync(string txnId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Get, $"/integrations/github/app/oauth/url?txnId={Uri.EscapeDataString(txnId)}", null, token), cancellationToken);

        return await ReadStringPropertyAsync(response, "oauthUrl", cancellationToken);
    }

    public async Task<IReadOnlyList<GithubAppInstallation>> GetGithubAppInstallationsAsync(CancellationToken cancellationToken = default)
    {
        var parsed = await GetJsonOrDefaultAsync<GithubAppInstallationsResponse>("/integrations/github/app/installations", cancellationToken);

        return parsed?.Installations?.ToArray() ?? Array.Empty<GithubAppInstallation>();
    }

    public async Task<IReadOnlyList<GithubAppInstallation>> GetLinkedGithubAppInstallationsAsync(CancellationToken cancellationToken = default)
    {
        var result = await GetJsonAsync<GithubAppInstallationsResponse>("/integrations/github/app/installations?scope=linked", cancellationToken);
        return result.Installations ?? [];
    }

    public async Task<IReadOnlyList<GithubAppRepository>> GetGithubAppRepositoriesAsync(string installationId, CancellationToken cancellationToken = default)
    {
        var path = "/integrations/github/app/installations/" + Uri.EscapeDataString(installationId) + "/repositories";
        return (await GetJsonAsync<GithubAppRepositoriesResponse>(path, cancellationToken)).Repositories;
    }

    public Task LinkGithubAppInstallationAsync(string installationId, string accountLogin, string? accountType, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            installationId,
            accountLogin,
            accountType
        };

        return SendForSuccessAsync(HttpMethod.Post, "/integrations/github/app/link-installation", body, cancellationToken);
    }

    private static async Task<string> ReadStringPropertyAsync(HttpResponseMessage response, string propertyName, CancellationToken cancellationToken)
    {
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(json);

        if (document.RootElement.TryGetProperty(propertyName, out var property) && !string.IsNullOrWhiteSpace(property.GetString()))
        {
            return property.GetString()!;
        }

        throw new InvalidOperationException($"{propertyName} not found in response.");
    }
}

public sealed record GoogleDownloadedFile(string FileName, byte[] Bytes);
