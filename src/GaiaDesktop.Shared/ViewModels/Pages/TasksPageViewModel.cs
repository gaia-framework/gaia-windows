using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Models.Tasks;
using GaiaDesktop.Shared.Models.Tasks;
using Gaia.Sdk.Contracts.Services.Tasks;
using System.Collections.ObjectModel;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed class TasksPageViewModel(IScheduledTasksService service) : ObservableObject, IDisposable
{
    private IReadOnlyList<ScheduledTask> _all = [];
    private CancellationTokenSource? _read;
    private string _filter = "upcoming";
    private string _search = string.Empty;
    private string _error = string.Empty;
    private bool _isLoading;
    private bool _isBusy;
    private ScheduledTask? _selected;

    public ObservableCollection<ScheduledTask> Items { get; } = [];

    public string Filter
    {
        get => _filter;
        set { if (SetProperty(ref _filter, value)) ApplyFilter(); }
    }

    public string Search
    {
        get => _search;
        set { if (SetProperty(ref _search, value)) ApplyFilter(); }
    }

    public string Error { get => _error; private set => SetProperty(ref _error, value); }
    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public ScheduledTask? Selected { get => _selected; set => SetProperty(ref _selected, value); }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        _read?.Cancel();
        _read?.Dispose();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _read = request;
        IsLoading = true;

        try
        {
            var tasks = await service.ListAsync(request.Token);
            if (request.IsCancellationRequested) return;

            _all = tasks;
            Error = string.Empty;
            ApplyFilter();
        }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested) Error = error.Message;
        }
        finally
        {
            if (ReferenceEquals(_read, request))
            {
                _read = null;
                IsLoading = false;
            }
        }
    }

    public async Task SaveAsync(ScheduledTaskDraft draft, ScheduledTask? original, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (IsBusy) throw new InvalidOperationException("Wait for the current task request to finish.");
        IsBusy = true;

        try
        {
            if (original is null)
            {
                await service.CreateAsync(draft.CreateRequest(), cancellationToken);
                Filter = "upcoming";
            }
            else
            {
                var latest = await service.GetAsync(original.Id, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                var update = draft.UpdateRequest(original, latest);
                if (update.Count > 0) await service.UpdateAsync(original.Id, update, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await RefreshAsync(cancellationToken);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ActAsync(ScheduledTask task, string action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (IsBusy) return;
        IsBusy = true;
        Error = string.Empty;

        try
        {
            await (action switch
            {
                "pause" => service.PauseAsync(task.Id, cancellationToken),
                "resume" => service.ResumeAsync(task.Id, cancellationToken),
                "cancel" => service.CancelAsync(task.Id, cancellationToken),
                "delete" => service.DeleteAsync(task.Id, cancellationToken),
                _ => throw new ArgumentOutOfRangeException(nameof(action)),
            });

            cancellationToken.ThrowIfCancellationRequested();
            await RefreshAsync(cancellationToken);
        }
        catch (Exception error)
        {
            if (!cancellationToken.IsCancellationRequested) Error = error.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task<IReadOnlyList<ScheduledTaskExecution>> HistoryAsync(ScheduledTask task, CancellationToken cancellationToken)
    {
        return service.ListExecutionsAsync(task.Id, cancellationToken);
    }

    private void ApplyFilter()
    {
        var selectedId = Selected?.Id;
        var tasks = _all.Where(task => MatchesFilter(task) && task.Text.Contains(Search, StringComparison.OrdinalIgnoreCase));
        tasks = Filter == "history" ? tasks.OrderByDescending(task => task.UpdatedAt) : tasks.OrderBy(task => task.NextTriggerAt);

        Items.Clear();
        foreach (var task in tasks) Items.Add(task);
        Selected = Items.FirstOrDefault(task => task.Id == selectedId);
    }

    private bool MatchesFilter(ScheduledTask task) => Filter switch
    {
        "upcoming" => task.Status == "active",
        "paused" => task.Status == "paused",
        "history" => task.Status is "completed" or "cancelled" or "failed",
        _ => true,
    };

    public void Dispose()
    {
        _read?.Cancel();
        _read?.Dispose();
        _read = null;
        _all = [];
        Items.Clear();
        Selected = null;
    }
}
