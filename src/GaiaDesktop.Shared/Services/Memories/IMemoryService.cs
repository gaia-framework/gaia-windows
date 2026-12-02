using Gaia.Sdk.Contracts.Models.Memories;

namespace GaiaDesktop.Shared.Services.Memories;

public interface IMemoryService
{
    Task<MemoryPage> ListAsync(string? query = null, int limit = 50, string? cursor = null, CancellationToken cancellationToken = default);
    Task<MemoryItem> UpdateAsync(string memoryId, string content, CancellationToken cancellationToken = default);
    Task DeleteAsync(string memoryId, CancellationToken cancellationToken = default);
    Task<ClearMemoriesResult> ClearAsync(CancellationToken cancellationToken = default);
}

public sealed class DuplicateMemoryException : Exception
{
    public DuplicateMemoryException() : base("An identical memory already exists.") { }
}
