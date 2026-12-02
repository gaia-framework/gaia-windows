using Gaia.Sdk.Contracts.Models.Memories;

namespace Gaia.Sdk.Memories;

public interface IMemoriesClient
{
    Task<MemoryPage> ListAsync(string? query = null, int limit = 50, string? cursor = null, CancellationToken cancellationToken = default);
    Task<MemoryItem> UpdateAsync(string memoryId, string content, CancellationToken cancellationToken = default);
    Task DeleteAsync(string memoryId, CancellationToken cancellationToken = default);
    Task<ClearMemoriesResult> ClearAsync(CancellationToken cancellationToken = default);
}
