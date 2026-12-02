using Gaia.Sdk.Contracts.Models.Tasks;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Contracts.Services.Tasks;

public interface IScheduledTasksService
{
    Task<IReadOnlyList<ScheduledTask>> ListAsync(CancellationToken cancellationToken = default);
    Task<ScheduledTask> GetAsync(string id, CancellationToken cancellationToken = default);
    Task<ScheduledTask> CreateAsync(JsonObject request, CancellationToken cancellationToken = default);
    Task<ScheduledTask> UpdateAsync(string id, JsonObject request, CancellationToken cancellationToken = default);
    Task PauseAsync(string id, CancellationToken cancellationToken = default);
    Task ResumeAsync(string id, CancellationToken cancellationToken = default);
    Task CancelAsync(string id, CancellationToken cancellationToken = default);
    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScheduledTaskExecution>> ListExecutionsAsync(string id, CancellationToken cancellationToken = default);
}
