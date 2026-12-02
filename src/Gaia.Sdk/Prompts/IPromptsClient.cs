using Gaia.Sdk.Contracts.Models.Prompts.Api;

namespace Gaia.Sdk.Prompts;

public interface IPromptsClient
{
    Task<IReadOnlyList<ApiPrompt>> ListPromptsAsync(CancellationToken cancellationToken = default);

    Task<ApiPrompt> GetPromptAsync(string promptId, CancellationToken cancellationToken = default);

    Task<ApiPrompt> CreatePromptAsync(CreatePromptRequest requestBody, CancellationToken cancellationToken = default);

    Task<ApiPrompt> UpdatePromptAsync(string promptId, UpdatePromptRequest requestBody, CancellationToken cancellationToken = default);

    Task DeletePromptAsync(string promptId, CancellationToken cancellationToken = default);
}
