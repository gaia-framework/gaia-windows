using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Model;

namespace Gaia.Sdk.Models;

public sealed class ModelsClient : GaiaApiClient, IModelsClient
{
    public ModelsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public async Task<ModelApiResponse> GetLanguageModelCatalogAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendJsonOrDefaultAsync<ModelApiResponse>(HttpMethod.Get, "/models?type=llm", null,
            "application/vnd.gaia.model-catalog+json, application/json;q=0.9", cancellationToken);
        return response ?? new ModelApiResponse();
    }

    public async Task<IReadOnlyList<ModelInfo>> GetLanguageModelsAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetLanguageModelCatalogAsync(cancellationToken);
        return response.Models ?? new List<ModelInfo>();
    }

    public async Task<IReadOnlyList<ModelInfo>> GetImageModelsAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetJsonOrDefaultAsync<ModelApiResponse>("/models?type=image", cancellationToken);
        return response?.Models ?? new List<ModelInfo>();
    }

    public async Task<IReadOnlyList<ModelInfo>> GetSpeechModelsAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetJsonOrDefaultAsync<ModelApiResponse>("/models?type=text_to_speech", cancellationToken);
        return response?.Models?.Where(model => model.Type == "text_to_speech").ToList() ?? [];
    }
}
