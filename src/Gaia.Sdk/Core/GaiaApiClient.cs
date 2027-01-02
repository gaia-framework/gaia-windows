using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Gaia.Sdk.Core;

internal sealed class GaiaSessionExpiredException()
    : HttpRequestException("Unauthorized and token refresh failed.", null, HttpStatusCode.Unauthorized);

public abstract class GaiaApiClient
{
    private readonly HttpClient _httpClient;
    private readonly IGaiaEndpointProvider _endpointProvider;
    private readonly IGaiaTokenProvider? _tokenProvider;
    private readonly IGaiaAuthRefreshHandler? _refreshHandler;

    protected GaiaApiClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider? tokenProvider = null,
        IGaiaAuthRefreshHandler? refreshHandler = null)
    {
        _httpClient = httpClient;
        _endpointProvider = endpointProvider;
        _tokenProvider = tokenProvider;
        _refreshHandler = refreshHandler;
    }

    private protected (string Endpoint, long? Generation) CurrentScope =>
        (_endpointProvider.ApiBaseUrl, (_tokenProvider as IGaiaAuthorizationNotifications)?.AuthorizationGeneration);

    // Keep the original endpoint and owner across 401 retries and continuation pages.
    private protected async Task<T> SendScopedAsync<T>(HttpMethod method, string path, object? body, CancellationToken token,
        (string Endpoint, long? Generation)? scope = null, bool allowRefresh = true)
    {
        var json = await SendScopedAsync(method, path, body, token, scope, allowRefresh);
        return JsonSerializer.Deserialize<T>(json, GaiaJson.Options) ?? throw new JsonException("Missing scoped response.");
    }

    private protected async Task<string> SendScopedAsync(HttpMethod method, string path, object? body, CancellationToken token,
        (string Endpoint, long? Generation)? scope = null, bool allowRefresh = true)
    {
        var expected = scope ?? CurrentScope;
        var destination = BuildUri(path);
        using var response = await SendOperationAsync(bearer =>
        {
            var request = CreateJsonRequest(method, path, body, bearer);
            if (request.RequestUri == destination && expected == CurrentScope)
                return request;

            request.Dispose();
            throw new OperationCanceledException("The GAIA session changed.", token);
        }, HttpCompletionOption.ResponseContentRead, true, null, token, allowRefresh);
        var json = await response.Content.ReadAsStringAsync(token);
        if (expected != CurrentScope)
            throw new OperationCanceledException("The GAIA session changed.", token);

        return json;
    }

    protected Task<T?> GetJsonOrDefaultAsync<T>(string relativePath, CancellationToken cancellationToken = default)
    {
        return SendJsonOrDefaultAsync<T>(HttpMethod.Get, relativePath, null, cancellationToken);
    }

    protected async Task<T> GetJsonAsync<T>(string relativePath, CancellationToken cancellationToken = default)
    {
        var result = await GetJsonOrDefaultAsync<T>(relativePath, cancellationToken);

        return result ?? throw new InvalidOperationException($"Failed to deserialize response for {relativePath}.");
    }

    protected Task<T?> SendJsonOrDefaultAsync<T>(HttpMethod method, string relativePath, object? body, CancellationToken cancellationToken = default)
        => SendJsonOrDefaultAsync<T>(method, relativePath, body, null, cancellationToken);

    protected async Task<T?> SendJsonOrDefaultAsync<T>(HttpMethod method, string relativePath, object? body, string? accept, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(token =>
        {
            var request = CreateJsonRequest(method, relativePath, body, token);
            if (accept != null) request.Headers.Accept.ParseAdd(accept);
            return request;
        }, cancellationToken);
        var content = await response.Content.ReadAsStringAsync(cancellationToken);

        if (typeof(T) == typeof(object) || string.IsNullOrWhiteSpace(content))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(content, GaiaJson.Options);
    }

    protected async Task<T> SendJsonAsync<T>(HttpMethod method, string relativePath, object? body, CancellationToken cancellationToken = default)
    {
        var result = await SendJsonOrDefaultAsync<T>(method, relativePath, body, cancellationToken);

        return result ?? throw new InvalidOperationException($"Failed to deserialize response for {relativePath}.");
    }

    protected async Task SendForSuccessAsync(HttpMethod method, string relativePath, object? body = null, CancellationToken cancellationToken = default)
    {
        using var _ = await SendAsync(token => CreateJsonRequest(method, relativePath, body, token), cancellationToken);
    }

    // Downloads reject errors without buffering a possibly unbounded error body.
    protected async Task<HttpResponseMessage> SendDownloadAsync(Func<string?, HttpRequestMessage> requestFactory, CancellationToken cancellationToken)
    {
        using var request = requestFactory(_tokenProvider?.GetAccessToken());
        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized && _refreshHandler != null)
        {
            response.Dispose();

            var token = await _refreshHandler.RefreshTokenAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(token))
                throw DownloadError(HttpStatusCode.Unauthorized);

            using var retry = requestFactory(token);

            response = await _httpClient.SendAsync(retry, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }

        if (response.IsSuccessStatusCode)
            return response;

        var status = response.StatusCode;
        response.Dispose();
        throw DownloadError(status);
    }

    private static HttpRequestException DownloadError(HttpStatusCode status)
    {
        var message = status == HttpStatusCode.Unauthorized
            ? "Sign in to GAIA again to download this file."
            : "The file could not be downloaded.";

        return new HttpRequestException(message, null, status);
    }

    protected Task<HttpResponseMessage> SendAsync(
        Func<string?, HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken = default) =>
        SendAsync(requestFactory, HttpCompletionOption.ResponseContentRead, cancellationToken);

    protected Task<HttpResponseMessage> SendAsync(
        Func<string?, HttpRequestMessage> requestFactory,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken = default) =>
        SendOperationAsync(requestFactory, completionOption, true, null, cancellationToken);

    private protected async Task<HttpResponseMessage> SendOperationAsync(
        Func<string?, HttpRequestMessage> requestFactory, HttpCompletionOption completionOption,
        bool useBearer, int? redirectStatus, CancellationToken cancellationToken, bool allowRefresh = true)
    {
        var token = useBearer ? _tokenProvider?.GetAccessToken() : null;
        var response = await _httpClient.SendAsync(requestFactory(token), completionOption, cancellationToken);

        if (allowRefresh && useBearer && response.StatusCode == HttpStatusCode.Unauthorized && _refreshHandler != null)
        {
            response.Dispose();
            var refreshed = await _refreshHandler.RefreshTokenAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(refreshed))
                throw new GaiaSessionExpiredException();
            response = await _httpClient.SendAsync(requestFactory(refreshed), completionOption, cancellationToken);
        }

        if (redirectStatus != (int)response.StatusCode)
            await EnsureSuccessAsync(response, cancellationToken);
        return response;
    }

    protected HttpRequestMessage CreateJsonRequest(HttpMethod method, string relativePath, object? body, string? bearerToken)
    {
        var request = new HttpRequestMessage(method, BuildUri(relativePath));

        ApplyBearer(request, bearerToken);

        if (body != null)
        {
            request.Content = JsonContent.Create(body, options: GaiaJson.Options);
        }

        return request;
    }

    protected Uri BuildUri(string relativePath)
    {
        var baseUrl = _endpointProvider.ApiBaseUrl.TrimEnd('/');
        var path = relativePath.StartsWith('/') ? relativePath : $"/{relativePath}";

        return new Uri($"{baseUrl}{path}", UriKind.Absolute);
    }

    protected static void ApplyBearer(HttpRequestMessage request, string? bearerToken)
    {
        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }
    }

    protected static StringContent CreateJsonContent(object body)
    {
        var json = JsonSerializer.Serialize(body, GaiaJson.Options);

        return new StringContent(json, Encoding.UTF8, "application/json");
    }

    protected static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        using var failedResponse = response;
        var body = response.Content == null ? null : await response.Content.ReadAsStringAsync(cancellationToken);
        var error = ParseApiError(body);

        throw new GaiaApiException(
            error.Message ?? $"GAIA API request failed: {(int)response.StatusCode} {response.ReasonPhrase}",
            response.StatusCode,
            error.Code,
            error.Retryable,
            error.Details) { Uncertain = error.Uncertain, Reason = error.Reason };
    }

    private static ParsedApiError ParseApiError(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return new ParsedApiError();
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new ParsedApiError();
            var hasDetails = root.TryGetProperty("details", out var detailsElement);
            var details = hasDetails
                ? JsonSerializer.Deserialize<object>(detailsElement.GetRawText(), GaiaJson.Options)
                : null;
            var retryable = TryGetBoolean(root, "retryable")
                ?? (hasDetails && detailsElement.ValueKind == JsonValueKind.Object
                    ? TryGetBoolean(detailsElement, "retryable")
                    : null);

            return new ParsedApiError(
                TryGetString(root, "message") ?? TryGetString(root, "error"),
                TryGetString(root, "code"),
                retryable,
                details,
                TryGetBoolean(root, "uncertain"),
                TryGetString(root, "reason"));
        }
        catch (JsonException)
        {
            return new ParsedApiError();
        }
    }

    private static string? TryGetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? TryGetBoolean(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private sealed record ParsedApiError(
        string? Message = null,
        string? Code = null,
        bool? Retryable = null,
        object? Details = null,
        bool? Uncertain = null,
        string? Reason = null);
}
