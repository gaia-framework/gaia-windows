using Gaia.Sdk.Contracts.Models.Assistants;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Assistants
{
    public interface IAssistantService
    {
        Task<List<Assistant>> GetAssistantsAsync();
        Task<Assistant?> CreateAssistantAsync(CreateAssistantParams assistantParams);
        Task<Assistant?> UpdateAssistantAsync(string assistantId, UpdateAssistantParams assistantParams);
        Task<bool> DeleteAssistantAsync(string assistantId);
    }
}
