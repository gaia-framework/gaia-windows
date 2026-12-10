using Gaia.Sdk.Contracts.Models.Memories;

namespace GaiaDesktop.Shared.Services.Memories;

public interface IMemoryService
{
    Task<FreshChatDefault> GetChatDefaultAsync(CancellationToken cancellationToken = default);
    Task<FreshChatDefault> SetChatDefaultAsync(bool fresh, CancellationToken cancellationToken = default);

    Task<OrganizeMemoryReceipt> OrganizeAsync(string? projectId, CancellationToken cancellationToken = default);
    Task<MemoryLearningPreference> GetLearningAsync(CancellationToken cancellationToken = default);
    Task<MemoryLearningPreference> SetLearningAsync(bool enabled, CancellationToken cancellationToken = default);
    Task<LearnedMemoryPage> ListLearnedAsync(string? cursor = null, CancellationToken cancellationToken = default);
    Task<MemoryRevisionReceipt> ChangeLearnedAsync(string id, LearnedMemoryChange change, CancellationToken cancellationToken = default);
    Task ForgetLearnedAsync(string id, CancellationToken cancellationToken = default);
    Task<MemoryPage> ListAsync(string? query = null, int limit = 50, string? cursor = null, CancellationToken cancellationToken = default);
    Task<MemoryItem> UpdateAsync(string memoryId, string content, CancellationToken cancellationToken = default);
    Task DeleteAsync(string memoryId, CancellationToken cancellationToken = default);
    Task<ClearMemoriesResult> ClearAsync(CancellationToken cancellationToken = default);
}

public sealed class DuplicateMemoryException : Exception
{
    public DuplicateMemoryException() : base("An identical memory already exists.") { }
}
