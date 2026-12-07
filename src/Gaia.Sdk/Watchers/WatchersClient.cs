using Gaia.Sdk.Core;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.Watchers;

public sealed record WatcherContextScope(string? ProjectId);

public sealed record Watcher(string Id, string Name, string Instruction, string Status,
    JsonObject Observe, JsonObject? Schedule, string Repeat, DateTimeOffset? NextCheckAt, string? LastError)
{
    public string MatchBehavior { get; init; } = "condition";
    public string FirstCheck { get; init; } = "evaluate";
    public string OnMatch { get; init; } = "notify";
    public string? ConversationId { get; init; }
    public WatcherContextScope? ContextScope { get; init; }
    public string? Engine { get; init; }
    public string? Model { get; init; }
    public string[]? LookupTools { get; init; }
    public string[]? ActionTools { get; init; }
    public JsonObject? Comparison { get; init; }
    public int? CooldownSeconds { get; init; }

    public string Title => string.IsNullOrWhiteSpace(Name) ? Instruction : Name;

    public string StatusLabel => Status.Replace('_', ' ');

    public string Source => string.Join(" · ", new[] {
        Observe["function"]?.ToString() ?? Observe["eventType"]?.ToString(),
        Observe["streamKey"]?.ToString()
    }.Where(value => !string.IsNullOrEmpty(value)));
}

public sealed record WatcherCheck(string Id, DateTimeOffset ScheduledAt, string Status, string? Decision,
    string? Summary, string? DeliveryStatus, DateTimeOffset? GapStartedAt, DateTimeOffset? GapEndedAt);

public interface IWatchersService
{
    Task<IReadOnlyList<Watcher>> ListAsync(CancellationToken token);
    Task<Watcher> GetAsync(string id, CancellationToken token);
    Task<WatcherCheck> GetCheckAsync(string watcherId, string checkId, CancellationToken token) => throw new NotSupportedException();
    Task<IReadOnlyList<WatcherCheck>> HistoryAsync(string id, CancellationToken token);
    Task SaveAsync(string? id, JsonObject body, CancellationToken token);
    Task PauseAsync(string id, CancellationToken token);
    Task ResumeAsync(string id, CancellationToken token);
    Task DeleteAsync(string id, CancellationToken token);
}

public sealed class WatchersClient(HttpClient http, IGaiaEndpointProvider endpoint,
    IGaiaTokenProvider tokens, IGaiaAuthRefreshHandler refresh)
    : GaiaApiClient(http, endpoint, tokens, refresh), IWatchersService
{
    private sealed record WatcherResult(Watcher Watcher);
    private sealed record ListResult(List<Watcher> Watchers);
    private sealed record HistoryResult(List<WatcherCheck> Checks);
    private sealed record CheckResult(WatcherCheck Check);

    private static string Path(string id) => $"/watchers/{Uri.EscapeDataString(id)}";

    public async Task<IReadOnlyList<Watcher>> ListAsync(CancellationToken token) =>
        (await GetJsonAsync<ListResult>("/watchers", token)).Watchers;

    public async Task<Watcher> GetAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<WatcherResult>(Path(id), token)).Watcher;

    public async Task<IReadOnlyList<WatcherCheck>> HistoryAsync(string id, CancellationToken token) =>
        (await GetJsonAsync<HistoryResult>($"{Path(id)}/checks", token)).Checks;

    public async Task<WatcherCheck> GetCheckAsync(string watcherId, string checkId, CancellationToken token) =>
        (await GetJsonAsync<CheckResult>($"{Path(watcherId)}/checks/{Uri.EscapeDataString(checkId)}", token)).Check;

    public Task SaveAsync(string? id, JsonObject body, CancellationToken token) =>
        SendForSuccessAsync(id is null ? HttpMethod.Post : HttpMethod.Patch, id is null ? "/watchers" : Path(id), body, token);

    public Task PauseAsync(string id, CancellationToken token) =>
        SendForSuccessAsync(HttpMethod.Post, $"{Path(id)}/pause", cancellationToken: token);

    public Task ResumeAsync(string id, CancellationToken token) =>
        SendForSuccessAsync(HttpMethod.Post, $"{Path(id)}/resume", cancellationToken: token);

    public Task DeleteAsync(string id, CancellationToken token) =>
        SendForSuccessAsync(HttpMethod.Delete, Path(id), cancellationToken: token);
}
