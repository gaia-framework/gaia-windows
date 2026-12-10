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

    public Task<FreshChatDefault> GetChatDefaultAsync(CancellationToken cancellationToken = default) =>
        _client.GetChatDefaultAsync(cancellationToken);

    public Task<FreshChatDefault> SetChatDefaultAsync(bool fresh, CancellationToken cancellationToken = default) =>
        _client.SetChatDefaultAsync(fresh, cancellationToken);

    public Task<OrganizeMemoryReceipt> OrganizeAsync(string? projectId, CancellationToken cancellationToken = default) =>
        _client.OrganizeAsync(projectId, cancellationToken);

    public Task<MemoryLearningPreference> GetLearningAsync(CancellationToken cancellationToken = default) =>
        _client.GetLearningAsync(cancellationToken);

    public Task<MemoryLearningPreference> SetLearningAsync(bool enabled, CancellationToken cancellationToken = default) =>
        _client.SetLearningAsync(enabled, cancellationToken);

    public Task<LearnedMemoryPage> ListLearnedAsync(string? cursor = null, CancellationToken cancellationToken = default) =>
        _client.ListLearnedAsync(cursor, cancellationToken);

    public Task<MemoryRevisionReceipt> ChangeLearnedAsync(string id, LearnedMemoryChange change, CancellationToken cancellationToken = default) => _client.ChangeLearnedAsync(id,change,cancellationToken);
    public Task ForgetLearnedAsync(string id, CancellationToken cancellationToken = default) =>
        _client.ForgetLearnedAsync(id, cancellationToken);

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
