using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Memories;

namespace Gaia.Sdk.Memories;

public sealed class MemoriesClient : GaiaApiClient, IMemoriesClient
{
    public MemoriesClient(HttpClient httpClient, IGaiaEndpointProvider endpointProvider, IGaiaTokenProvider tokenProvider, IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler) { }

    public Task<FreshChatDefault> GetChatDefaultAsync(CancellationToken cancellationToken = default) =>
        GetJsonAsync<FreshChatDefault>("/memories/chat-default", cancellationToken);

    public Task<FreshChatDefault> SetChatDefaultAsync(bool fresh, CancellationToken cancellationToken = default) =>
        SendJsonAsync<FreshChatDefault>(HttpMethod.Put, "/memories/chat-default", new { fresh }, cancellationToken);

    public Task<OrganizeMemoryReceipt> OrganizeAsync(string? projectId, CancellationToken cancellationToken = default) =>
        SendJsonAsync<OrganizeMemoryReceipt>(HttpMethod.Post, "/memories/organize", new Dictionary<string, string?> { ["projectId"] = projectId }, cancellationToken);

    public Task<MemoryLearningPreference> GetLearningAsync(CancellationToken cancellationToken = default) =>
        GetJsonAsync<MemoryLearningPreference>("/memories/learning", cancellationToken);

    public Task<MemoryLearningPreference> SetLearningAsync(bool enabled, CancellationToken cancellationToken = default) =>
        SendJsonAsync<MemoryLearningPreference>(HttpMethod.Put, "/memories/learning", new { enabled }, cancellationToken);

    public Task<LearnedMemoryPage> ListLearnedAsync(string? cursor = null, CancellationToken cancellationToken = default) =>
        GetJsonAsync<LearnedMemoryPage>(cursor is null ? "/memories/learned" : "/memories/learned?cursor=" + Uri.EscapeDataString(cursor), cancellationToken);

    public Task<MemoryRevisionReceipt> ChangeLearnedAsync(string id, LearnedMemoryChange change, CancellationToken cancellationToken = default) => SendJsonAsync<MemoryRevisionReceipt>(HttpMethod.Patch, $"/memories/learned/{Uri.EscapeDataString(id)}", change, cancellationToken);
    public Task ForgetLearnedAsync(string id, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, $"/memories/learned/{Uri.EscapeDataString(id)}", null, cancellationToken);

    public Task<MemoryPage> ListAsync(string? query = null, int limit = 50, string? cursor = null, CancellationToken cancellationToken = default)
    {
        var values = new List<string> { $"limit={Math.Clamp(limit, 1, 100)}" };
        if (!string.IsNullOrWhiteSpace(query)) values.Add($"query={Uri.EscapeDataString(query.Trim())}");
        if (!string.IsNullOrWhiteSpace(cursor)) values.Add($"cursor={Uri.EscapeDataString(cursor)}");
        return GetJsonAsync<MemoryPage>($"/memories?{string.Join("&", values)}", cancellationToken);
    }

    public async Task<MemoryItem> UpdateAsync(string memoryId, string content, CancellationToken cancellationToken = default)
    {
        var response = await SendJsonAsync<UpdateMemoryResponse>(HttpMethod.Patch, $"/memories/{Uri.EscapeDataString(memoryId)}", new UpdateMemoryRequest { Memory = content }, cancellationToken);
        return response.Memory;
    }

    public Task DeleteAsync(string memoryId, CancellationToken cancellationToken = default) =>
        SendForSuccessAsync(HttpMethod.Delete, $"/memories/{Uri.EscapeDataString(memoryId)}", null, cancellationToken);

    public Task<ClearMemoriesResult> ClearAsync(CancellationToken cancellationToken = default) =>
        SendJsonAsync<ClearMemoriesResult>(HttpMethod.Delete, "/memories", null, cancellationToken);
}
