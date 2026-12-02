using Gaia.Sdk.Assistants;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Services.Assistants;
using Gaia.Sdk.Contracts.Services.Common;

namespace GaiaDesktop.Services.Assistants
{
    public class AssistantService : IAssistantService
    {
        private readonly IAssistantsClient _assistantsClient;
        private readonly ILoggerService _loggerService;
        
        public AssistantService(IAssistantsClient assistantsClient, ILoggerService loggerService)
        {
            _assistantsClient = assistantsClient;
            _loggerService = loggerService;
        }

        public async Task<List<Assistant>> GetAssistantsAsync()
        {
            try
            {
                return (await _assistantsClient.GetAssistantsAsync()).ToList();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get assistants from GAIA API.");
                throw;
            }
        }

        public async Task<Assistant?> CreateAssistantAsync(CreateAssistantParams assistantParams)
        {
            try
            {
                return await _assistantsClient.CreateAssistantAsync(assistantParams);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to create assistant through GAIA API.");
                return null;
            }
        }

        public async Task<Assistant?> UpdateAssistantAsync(string assistantId, UpdateAssistantParams assistantParams)
        {
            try
            {
                return await _assistantsClient.UpdateAssistantAsync(assistantId, assistantParams);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to update assistant through GAIA API.");
                return null;
            }
        }

        public async Task<bool> DeleteAssistantAsync(string assistantId)
        {
            try
            {
                return await _assistantsClient.DeleteAssistantAsync(assistantId);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to delete assistant through GAIA API.");
                return false;
            }
        }
    }
}
