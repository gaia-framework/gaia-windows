using System.Text.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Assistants;

namespace Gaia.Sdk.Assistants;

public sealed class AssistantsClient : GaiaApiClient, IAssistantsClient
{
    public AssistantsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public async Task<IReadOnlyList<Assistant>> GetAssistantsAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetJsonOrDefaultAsync<GetAssistantsResponse>("/assistants", cancellationToken);
        return response?.Assistants ?? new List<Assistant>();
    }

    public async Task<Assistant> GetAssistantAsync(string assistantId, CancellationToken cancellationToken = default)
    {
        var payload = await GetJsonAsync<JsonElement>($"/assistants/{Uri.EscapeDataString(assistantId)}", cancellationToken);
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("assistant", out var wrapped))
            payload = wrapped;

        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("id", out var id)
            || id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString()))
            throw new InvalidDataException("The response did not contain an assistant with an ID.");

        return payload.Deserialize<Assistant>(GaiaJson.Options)!;
    }

    public Task<Assistant?> CreateAssistantAsync(CreateAssistantParams assistantParams, CancellationToken cancellationToken = default)
    {
        return SendJsonOrDefaultAsync<Assistant>(HttpMethod.Post, "/assistants", assistantParams, cancellationToken);
    }

    public Task<Assistant?> UpdateAssistantAsync(
        string assistantId,
        UpdateAssistantParams assistantParams,
        CancellationToken cancellationToken = default)
    {
        var body = System.Text.Json.JsonSerializer.SerializeToNode(assistantParams, GaiaJson.Options)!.AsObject();
        if (assistantParams.HasTools && assistantParams.Tools is null) body["tools"] = null;
        if (assistantParams.HasVoiceDelegationMode) body["voiceDelegationMode"] = assistantParams.VoiceDelegationMode;
        return SendJsonOrDefaultAsync<Assistant>(
            HttpMethod.Patch,
            $"/assistants/{Uri.EscapeDataString(assistantId)}",
            body,
            cancellationToken);
    }

    public async Task<bool> DeleteAssistantAsync(string assistantId, CancellationToken cancellationToken = default)
    {
        await SendForSuccessAsync(HttpMethod.Delete, $"/assistants/{Uri.EscapeDataString(assistantId)}", cancellationToken: cancellationToken);
        return true;
    }
}
