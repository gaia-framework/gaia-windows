using Gaia.Sdk.Contracts.Models.Model;

namespace GaiaDesktop.Shared.Services.Models
{
    public interface IModelService
    {
        Task<ModelApiResponse> GetModelCatalogAsync();
        Task<List<ModelInfo>> GetModelsAsync();
        Task<List<ModelInfo>> GetImageModelsAsync();
        Task<List<ModelInfo>> GetSpeechModelsAsync() => Task.FromResult(new List<ModelInfo>());
    }
}
