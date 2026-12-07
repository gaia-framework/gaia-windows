using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Watchers;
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
        Items = all.Where(item => string.IsNullOrWhiteSpace(search) ||
            item.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            item.Instruction.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            item.Source.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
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
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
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

    public Task SaveAsync(Watcher? original, JsonObject body, CancellationToken token) =>
        original is not null && body.Count == 0 ? Task.CompletedTask : service.SaveAsync(original?.Id, body, token);

    public Task ToggleAsync(Watcher item, CancellationToken token) =>
        item.Status == "active" ? service.PauseAsync(item.Id, token) : service.ResumeAsync(item.Id, token);

    public Task DeleteAsync(Watcher item, CancellationToken token) => service.DeleteAsync(item.Id, token);
}
