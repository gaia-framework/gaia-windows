using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Tasks;
using Gaia.Sdk.Contracts.Services.Tasks;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Tasks;

public sealed class ScheduledTasksClient(
    HttpClient httpClient,
    IGaiaEndpointProvider endpointProvider,
    IGaiaTokenProvider tokenProvider,
    IGaiaAuthRefreshHandler refreshHandler)
    : GaiaApiClient(httpClient, endpointProvider, tokenProvider, refreshHandler), IScheduledTasksService
{
    public async Task<IReadOnlyList<ScheduledTask>> ListAsync(CancellationToken cancellationToken = default)
    {
        return await GetJsonAsync<List<ScheduledTask>>("/tasks", cancellationToken);
    }

    public Task<ScheduledTask> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<ScheduledTask>(Path(id), cancellationToken);
    }

    public Task<ScheduledTask> CreateAsync(JsonObject request, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<ScheduledTask>(HttpMethod.Post, "/tasks", request, cancellationToken);
    }

    public Task<ScheduledTask> UpdateAsync(string id, JsonObject request, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<ScheduledTask>(HttpMethod.Put, Path(id), request, cancellationToken);
    }

    public Task PauseAsync(string id, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Post, $"{Path(id)}/pause", cancellationToken: cancellationToken);
    }

    public Task ResumeAsync(string id, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Post, $"{Path(id)}/resume", cancellationToken: cancellationToken);
    }

    public Task CancelAsync(string id, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Post, $"{Path(id)}/cancel", cancellationToken: cancellationToken);
    }

    public Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Delete, Path(id), cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<ScheduledTaskExecution>> ListExecutionsAsync(string id, CancellationToken cancellationToken = default)
    {
        return await GetJsonAsync<List<ScheduledTaskExecution>>($"{Path(id)}/executions", cancellationToken);
    }

    private static string Path(string id) => $"/tasks/{Uri.EscapeDataString(id)}";
}
