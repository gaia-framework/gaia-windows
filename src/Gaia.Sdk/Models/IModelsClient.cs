using Gaia.Sdk.Contracts.Models.Model;

namespace Gaia.Sdk.Models;

public interface IModelsClient
{
    Task<ModelApiResponse> GetLanguageModelCatalogAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ModelInfo>> GetLanguageModelsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ModelInfo>> GetImageModelsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ModelInfo>> GetSpeechModelsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ModelInfo>>(Array.Empty<ModelInfo>());
}
