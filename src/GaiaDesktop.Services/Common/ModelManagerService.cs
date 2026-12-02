using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Models.Model;
using Gaia.Sdk.Contracts.Resources;
using GaiaDesktop.Shared.Services.Models;

namespace GaiaDesktop.Services.Common
{
    public class ModelManagerService : IModelManagerService
    {
        private readonly IModelService _modelService;

        private List<string> _dynamicModels;
        private Dictionary<string, ModelInfo> _modelCatalog;
        private readonly object _lock = new object();

        public string DefaultModel { get; private set; } = ModelConstants.DefaultChatModel;

        public ModelManagerService(IModelService modelService)
        {
            _modelService = modelService;

            _dynamicModels = new List<string>();
            _modelCatalog = new Dictionary<string, ModelInfo>(StringComparer.OrdinalIgnoreCase);
        }

        public async Task RefreshDynamicModelsAsync()
        {
            var apiModels = await FetchModelsFromApi();
            lock (_lock)
            {
                _dynamicModels = apiModels;
            }
        }

        public async Task<List<string>> FetchModelsFromApi()
        {
            try
            {
                var response = await _modelService.GetModelCatalogAsync();
                DefaultModel = string.IsNullOrWhiteSpace(response.DefaultModel)
                    ? ModelConstants.DefaultChatModel
                    : response.DefaultModel;
                var models = response.Models ?? new List<ModelInfo>();
                lock (_lock)
                {
                    _modelCatalog = models
                        .Where(model => !string.IsNullOrWhiteSpace(model.Id))
                        .ToDictionary(model => model.Id, StringComparer.OrdinalIgnoreCase);
                }
                return models.Select(m => m.Id).ToList();
            }
            catch (Exception ex)
            {
                Console.Write(ex.ToString());
                return new List<string>();
            }
        }

        public async Task<List<string>> FetchImageModelsFromApi()
        {
            try
            {
                var response = await _modelService.GetImageModelsAsync();
                return response.Select(m => m.Id).ToList();
            }
            catch (Exception ex)
            {
                Console.Write(ex.ToString());
                return new List<string>();
            }
        }

        public Task<List<ModelInfo>> FetchSpeechModelsFromApi() => _modelService.GetSpeechModelsAsync();

        public bool SupportsInput(string modelId, string modality)
        {
            if (string.IsNullOrWhiteSpace(modelId) || string.IsNullOrWhiteSpace(modality))
            {
                return false;
            }

            lock (_lock)
            {
                return _modelCatalog.TryGetValue(modelId, out var model)
                    && model.InputModalities?.Any(value => string.Equals(value, modality, StringComparison.OrdinalIgnoreCase)) == true;
            }
        }

        public ModelInfo? FindModel(string modelId)
        {
            lock (_lock) return _modelCatalog.GetValueOrDefault(modelId);
        }
    }
}
