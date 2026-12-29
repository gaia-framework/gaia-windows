using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Core;
using Gaia.Sdk.Watchers;
using System.Net;
using System.Text.Json.Nodes;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed partial class WatchersPageViewModel(IWatchersService service) : ObservableObject
{
    private IReadOnlyList<Watcher> all = [];
    private string search = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<Watcher> Items { get; private set; } = [];

    [ObservableProperty]
    public partial string Feedback { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool Busy { get; private set; }

    public IReadOnlyList<string> StatusFilters { get; } = ["All", "Active", "Paused", "Completed", "Needs attention"];

    [ObservableProperty]
    public partial string StatusFilter { get; set; } = "All";

    partial void OnStatusFilterChanged(string value) => Filter();

    public string Search
    {
        get => search;
        set
        {
            if (SetProperty(ref search, value)) Filter();
        }
    }

    public async Task RefreshAsync(CancellationToken token)
    {
        var items = await service.ListAsync(token);
        token.ThrowIfCancellationRequested();
        all = items;
        Filter();
    }

    private void Filter()
    {
        var query = search.Trim();
        Items = all
            .Where(item => StatusFilter == "All" || string.Equals(StatusFilter, item.StatusLabel, StringComparison.OrdinalIgnoreCase))
            .Where(item => query.Length == 0 ||
                item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Instruction.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.Source.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public async Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationToken token)
    {
        if (Busy || token.IsCancellationRequested) return;
        Busy = true;
        Feedback = string.Empty;

        try
        {
            await action(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The watcher view cancelled the operation.
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested) Feedback = error.Message;
        }
        finally
        {
            Busy = false;
        }
    }

    public Task<IReadOnlyList<WatcherCheck>> HistoryAsync(string id, CancellationToken token) =>
        service.HistoryAsync(id, token);

    public async Task<(Watcher Watcher, IReadOnlyList<WatcherCheck> Checks, string? Notice)> ReadSourceAsync(
        WorkflowWatcherSource source, CancellationToken token)
    {
        Watcher watcher;
        try
        {
            watcher = await service.GetAsync(source.WatcherId, token);
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
        {
            throw new InvalidOperationException("The originating Watcher is unavailable for this account.", error);
        }

        if (source.CheckId is null)
        {
            var checks = await HistoryAsync(source.WatcherId, token);
            return (watcher, checks, "This execution predates recorded check links. Recent checks are shown below.");
        }

        try
        {
            var check = await service.GetCheckAsync(source.WatcherId, source.CheckId, token);
            return (watcher, [check], null);
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.Forbidden)
        {
            return (watcher, [], "The originating check is unavailable in this Watcher’s history.");
        }
    }

    public Task SaveAsync(Watcher? original, JsonObject body, CancellationToken token) =>
        original is not null && body.Count == 0 ? Task.CompletedTask : service.SaveAsync(original?.Id, body, token);

    public Task ToggleAsync(Watcher item, CancellationToken token) =>
        item.Status == "active" ? service.PauseAsync(item.Id, token) : service.ResumeAsync(item.Id, token);

    public Task DeleteAsync(Watcher item, CancellationToken token) => service.DeleteAsync(item.Id, token);
}
