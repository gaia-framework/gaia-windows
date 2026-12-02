using Gaia.Sdk.Contracts.Models.Assistants;

namespace Gaia.Sdk.Assistants;

public interface IAssistantsClient
{
    Task<IReadOnlyList<Assistant>> GetAssistantsAsync(CancellationToken cancellationToken = default);

    Task<Assistant> GetAssistantAsync(string assistantId, CancellationToken cancellationToken = default);

    Task<Assistant?> CreateAssistantAsync(CreateAssistantParams assistantParams, CancellationToken cancellationToken = default);

    Task<Assistant?> UpdateAssistantAsync(string assistantId, UpdateAssistantParams assistantParams, CancellationToken cancellationToken = default);

    Task<bool> DeleteAssistantAsync(string assistantId, CancellationToken cancellationToken = default);
}
