using Gaia.Sdk.Contracts.Models.Prompts.Api;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Prompts
{
    public interface IPromptsService
    {
        Task<IReadOnlyList<ApiPrompt>> ListPromptsAsync();
        Task<ApiPrompt> GetPromptAsync(string promptId);

        Task<ApiPrompt> CreatePromptAsync(CreatePromptRequest request);
        Task<ApiPrompt> UpdatePromptAsync(string promptId, UpdatePromptRequest request);

        Task DeletePromptAsync(string promptId);
    }
}
