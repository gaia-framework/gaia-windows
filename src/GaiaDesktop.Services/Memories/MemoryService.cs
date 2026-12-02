using System.Net;
using Gaia.Sdk.Core;
using Gaia.Sdk.Memories;
using Gaia.Sdk.Contracts.Models.Memories;
using GaiaDesktop.Shared.Services.Memories;

namespace GaiaDesktop.Services.Memories;

public sealed class MemoryService : IMemoryService
{
    private readonly IMemoriesClient _client;

    public MemoryService(IMemoriesClient client) => _client = client;

    public Task<MemoryPage> ListAsync(string? query = null, int limit = 50, string? cursor = null, CancellationToken cancellationToken = default) =>
        _client.ListAsync(query, limit, cursor, cancellationToken);

    public async Task<MemoryItem> UpdateAsync(string memoryId, string content, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _client.UpdateAsync(memoryId, content, cancellationToken);
        }
        catch (GaiaApiException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            throw new DuplicateMemoryException();
        }
    }

    public Task DeleteAsync(string memoryId, CancellationToken cancellationToken = default) => _client.DeleteAsync(memoryId, cancellationToken);
    public Task<ClearMemoriesResult> ClearAsync(CancellationToken cancellationToken = default) => _client.ClearAsync(cancellationToken);
}
