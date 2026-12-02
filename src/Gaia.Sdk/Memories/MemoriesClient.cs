using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Memories;

namespace Gaia.Sdk.Memories;

public sealed class MemoriesClient : GaiaApiClient, IMemoriesClient
{
    public MemoriesClient(HttpClient httpClient, IGaiaEndpointProvider endpointProvider, IGaiaTokenProvider tokenProvider, IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler) { }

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
