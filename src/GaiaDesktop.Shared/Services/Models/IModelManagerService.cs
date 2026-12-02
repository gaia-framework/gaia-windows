using System.Collections.Generic;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Models
{
    public interface IModelManagerService
    {
        string DefaultModel { get; }
        Task RefreshDynamicModelsAsync();
        Task<List<string>> FetchModelsFromApi();
        Task<List<string>> FetchImageModelsFromApi();
        Task<List<Gaia.Sdk.Contracts.Models.Model.ModelInfo>> FetchSpeechModelsFromApi() =>
            Task.FromResult(new List<Gaia.Sdk.Contracts.Models.Model.ModelInfo>());
        bool SupportsInput(string modelId, string modality);
        Gaia.Sdk.Contracts.Models.Model.ModelInfo? FindModel(string modelId);
    }
}
