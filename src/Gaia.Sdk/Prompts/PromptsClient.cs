using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using System.Text.Json;

namespace Gaia.Sdk.Prompts;

public sealed class PromptsClient : GaiaApiClient, IPromptsClient
{
    public PromptsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public async Task<IReadOnlyList<ApiPrompt>> ListPromptsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Get, "/prompts", null, token), cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParsePromptsList(json);
    }

    public async Task<ApiPrompt> GetPromptAsync(string promptId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Get, $"/prompts/{Uri.EscapeDataString(promptId)}", null, token), cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParsePrompt(json);
    }

    public async Task<ApiPrompt> CreatePromptAsync(CreatePromptRequest requestBody, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Post, "/prompts", requestBody, token), cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParsePrompt(json);
    }

    public async Task<ApiPrompt> UpdatePromptAsync(string promptId, UpdatePromptRequest requestBody, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Put, $"/prompts/{Uri.EscapeDataString(promptId)}", requestBody, token), cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParsePrompt(json);
    }

    public Task DeletePromptAsync(string promptId, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Delete, $"/prompts/{Uri.EscapeDataString(promptId)}", cancellationToken: cancellationToken);
    }

    private static IReadOnlyList<ApiPrompt> ParsePromptsList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<ApiPrompt>();
        }

        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return JsonSerializer.Deserialize<List<ApiPrompt>>(json, GaiaJson.Options) ?? new List<ApiPrompt>();
        }

        if (document.RootElement.TryGetProperty("prompts", out var promptsElement))
        {
            return JsonSerializer.Deserialize<List<ApiPrompt>>(promptsElement.GetRawText(), GaiaJson.Options) ?? new List<ApiPrompt>();
        }

        var wrapper = JsonSerializer.Deserialize<PromptsListResponse>(json, GaiaJson.Options);
        return wrapper?.Prompts ?? new List<ApiPrompt>();
    }

    private static ApiPrompt ParsePrompt(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidOperationException("Empty response payload.");
        }

        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("prompt", out var promptElement))
        {
            return JsonSerializer.Deserialize<ApiPrompt>(promptElement.GetRawText(), GaiaJson.Options)
                ?? throw new InvalidOperationException("Invalid prompt payload.");
        }

        return JsonSerializer.Deserialize<ApiPrompt>(json, GaiaJson.Options)
            ?? throw new InvalidOperationException("Invalid prompt payload.");
    }
}
