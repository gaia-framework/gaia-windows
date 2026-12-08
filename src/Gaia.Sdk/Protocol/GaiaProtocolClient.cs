using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Protocol;

public sealed record RedirectOrJson<T>(HttpStatusCode Status, Uri? Location, T? Body);

/// <summary>Executes versioned HTTP operations using the configured GAIA endpoint and credentials.</summary>
public sealed partial class GaiaProtocolClient : GaiaApiClient
{
    public GaiaProtocolClient(HttpClient httpClient, IGaiaEndpointProvider endpoint,
        IGaiaTokenProvider? tokenProvider = null, IGaiaAuthRefreshHandler? refreshHandler = null)
        : base(httpClient, endpoint, tokenProvider, refreshHandler) { }

    public Task<Models.IntegrationsListGithubAppInstallationsResponse> IntegrationsListGithubAppInstallationsAsync(CancellationToken cancellationToken) =>
        IntegrationsListGithubAppInstallationsAsync(scope: null, cancellationToken: cancellationToken);

    // A factory creates fresh content for an authenticated retry, including uploads.
    private async Task<HttpResponseMessage> SendResponseAsync(Func<HttpRequestMessage> create, bool useBearer = true, int? redirectStatus = null, CancellationToken cancellationToken = default)
    {
        HttpRequestMessage? attempt = null;
        try
        {
            return await SendOperationAsync(token =>
            {
                attempt?.Dispose();
                attempt = create();
                attempt.RequestUri = BuildUri(attempt.RequestUri!.OriginalString);
                ApplyBearer(attempt, token);
                return attempt;
            }, HttpCompletionOption.ResponseHeadersRead, useBearer, redirectStatus, cancellationToken);
        }
        finally
        {
            attempt?.Dispose();
        }
    }

    private static FormUrlEncodedContent EncodeForm<T>(T form)
    {
        var fields = JsonSerializer.SerializeToElement(form, GaiaJson.Options);
        return new FormUrlEncodedContent(fields.EnumerateObject().Select(field =>
            KeyValuePair.Create(field.Name, field.Value.GetString())));
    }

    private async Task<T> ReadAsync<T>(Func<HttpRequestMessage> create, bool useBearer = true, CancellationToken cancellationToken = default)
    {
        using var response = await SendResponseAsync(create, useBearer, cancellationToken: cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(GaiaJson.Options, cancellationToken)
            ?? throw new JsonException($"Expected a {typeof(T).Name} response.");
    }

    private async Task<RedirectOrJson<T>> ReadRedirectAsync<T>(Func<HttpRequestMessage> create, int redirectStatus,
        bool useBearer = true, CancellationToken cancellationToken = default)
    {
        using var response = await SendResponseAsync(create, useBearer, redirectStatus, cancellationToken);
        if ((int)response.StatusCode == redirectStatus)
            return new(response.StatusCode, response.Headers.Location, default);
        var body = await response.Content.ReadFromJsonAsync<T>(GaiaJson.Options, cancellationToken)
            ?? throw new JsonException($"Expected a {typeof(T).Name} response.");
        return new(response.StatusCode, null, body);
    }

    private async Task SendEmptyAsync(Func<HttpRequestMessage> create, bool useBearer = true, CancellationToken cancellationToken = default)
    {
        using var response = await SendResponseAsync(create, useBearer, cancellationToken: cancellationToken);
    }
}
