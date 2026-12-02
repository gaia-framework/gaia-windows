using Gaia.Sdk.Models;
using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Models;

namespace GaiaDesktop.Services.Models
{
    public class ModelService : IModelService
    {
        private readonly IModelsClient _modelsClient;
        private readonly ILoggerService _loggerService;

        public ModelService(IModelsClient modelsClient, ILoggerService loggerService)
        {
            _modelsClient = modelsClient;
            _loggerService = loggerService;
        }

        public async Task<List<ModelInfo>> GetModelsAsync()
        {
            return (await GetModelCatalogAsync()).Models ?? new List<ModelInfo>();
        }

        public async Task<List<ModelInfo>> GetSpeechModelsAsync()
        {
            try { return (await _modelsClient.GetSpeechModelsAsync()).ToList(); }
            catch (Exception)
            {
                // Older servers remain usable via Provider default; never guess a model.
                return [];
            }
        }

        public async Task<ModelApiResponse> GetModelCatalogAsync()
        {
            try
            {
                return await _modelsClient.GetLanguageModelCatalogAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get language models from GAIA API.");
                return new ModelApiResponse();
            }
        }

        public async Task<List<ModelInfo>> GetImageModelsAsync()
        {
            try
            {
                return (await _modelsClient.GetImageModelsAsync()).ToList();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get image models from GAIA API.");
                return new List<ModelInfo>();
            }
        }
    }
}
