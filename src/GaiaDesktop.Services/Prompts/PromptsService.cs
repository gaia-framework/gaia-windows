using Gaia.Sdk.Prompts;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Prompts;

namespace GaiaDesktop.Services.Prompts
{
    public sealed class PromptsService : IPromptsService
    {
        private readonly IPromptsClient _promptsClient;
        private readonly ILoggerService _loggerService;

        public PromptsService(IPromptsClient promptsClient, ILoggerService loggerService)
        {
            _promptsClient = promptsClient;
            _loggerService = loggerService;
        }

        public async Task<IReadOnlyList<ApiPrompt>> ListPromptsAsync()
        {
            try
            {
                return await _promptsClient.ListPromptsAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to list prompts from GAIA API.");
                throw;
            }
        }

        public async Task<ApiPrompt> GetPromptAsync(string promptId)
        {
            try
            {
                return await _promptsClient.GetPromptAsync(promptId);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get prompt from GAIA API.");
                throw;
            }
        }

        public async Task<ApiPrompt> CreatePromptAsync(CreatePromptRequest request)
        {
            try
            {
                return await _promptsClient.CreatePromptAsync(request);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to create prompt through GAIA API.");
                throw;
            }
        }

        public async Task<ApiPrompt> UpdatePromptAsync(string promptId, UpdatePromptRequest request)
        {
            try
            {
                return await _promptsClient.UpdatePromptAsync(promptId, request);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to update prompt through GAIA API.");
                throw;
            }
        }

        public async Task DeletePromptAsync(string promptId)
        {
            try
            {
                await _promptsClient.DeletePromptAsync(promptId);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to delete prompt through GAIA API.");
                throw;
            }
        }
    }
}
