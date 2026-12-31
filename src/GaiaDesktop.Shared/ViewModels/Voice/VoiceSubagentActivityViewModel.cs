using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Dto.Subagents;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Subagents;
using GaiaDesktop.Shared.ViewModels.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Voice;

/// <summary>Accepted call task ownership survives dialog dismissal and audio teardown.</summary>
public sealed class VoiceSubagentActivityViewModel(
    string conversationId, string parentRunId, ISubagentsService service,
    IChatMessageViewModelFactory factory, IDispatcherService dispatcher, IWindowsClipboardService clipboard) : ObservableObject, IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool disposed;
    private bool settled;
    internal bool NeedsRefresh => !disposed && !settled;
    private string error = "";
    public string ParentRunId { get; } = parentRunId;
    public string ConversationId { get; } = conversationId;
    public ObservableCollection<SubagentWorkerViewModel> Workers { get; } = [];
    public TeamParent? Team { get; private set; }

    public bool HasWorkers => Workers.Count > 0 || Team != null;
    public bool NeedsAttention => Error.Length > 0 || Workers.Any(worker => worker.StatusLabel is "Needs approval" or "Needs attention" || worker.HasError);
    public string Label => (Team == null ? $"Subagents ({Workers.Count})" : $"Agent team · {TeamLabels.State(Team.Status)}")
        + (NeedsAttention ? " · Needs attention" : "");
    public string Error { get => error; private set { SetProperty(ref error, value); Notify(); } }

    public async Task RefreshAsync(CancellationToken token)
    {
        if (disposed || settled || !await gate.WaitAsync(0, token)) return;
        try
        {
            var activity = await service.GetActivityAsync(ConversationId, ParentRunId, token);
            ValidateActivity(activity);
            await dispatcher.RunOnUIThreadAsync(() => ApplyActivity(activity, token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The caller cancelled the activity refresh.
        }
        catch (Exception exception)
        {
            await dispatcher.RunOnUIThreadAsync(() => { if (!disposed && !token.IsCancellationRequested) Error = exception.Message; });
        }
        finally { gate.Release(); }
    }

    private void ValidateActivity(SubagentActivity activity)
    {
        if (activity.ParentRun.Id != ParentRunId || activity.ParentRun.ConversationId != ConversationId
            || activity.Workers.Any(worker => worker.ParentConversationId is { } owner ? owner != ConversationId : worker.ParentRunId != ParentRunId))
            throw new InvalidDataException("Subagent activity does not belong to this call task.");
    }

    private void ApplyActivity(SubagentActivity activity, CancellationToken token)
    {
        if (disposed || token.IsCancellationRequested)
            return;

        Team = activity.TeamMode ? new(ParentRunId, activity.Team?.Objective ?? "Live task",
            activity.Team?.Status ?? activity.ParentRun.Status, activity.Team != null) : null;
        foreach (var removed in Workers.Where(worker => !activity.Workers.Any(item => item.Id == worker.Id)).ToArray())
        {
            removed.PropertyChanged -= WorkerChanged;
            removed.Dispose();
            Workers.Remove(removed);
        }

        foreach (var worker in activity.Workers)
        {
            var current = UpdateWorker(Workers, worker, trackChanges: true);
            current.SetActiveParent(activity.ParentRun.Status is "queued" or "running" ? ParentRunId : null);
            if (current.IsExpanded && !current.RefreshCommand.IsRunning && (current.NeedsDetailRefresh || current.HasError))
                current.RefreshCommand.Execute(null);
        }

        Error = "";
        settled = activity.ParentRun.Status is "completed" or "failed" or "cancelled" && activity.Workers.All(worker => worker.State == "closed");
        Notify();
    }

    private SubagentWorkerViewModel UpdateWorker(ObservableCollection<SubagentWorkerViewModel> rows, SubagentDto worker, bool trackChanges)
    {
        var current = rows.FirstOrDefault(item => item.Id == worker.Id);
        if (current != null)
        {
            current.Update(worker);
            return current;
        }

        current = new(worker, service, factory, dispatcher, clipboard);
        if (trackChanges)
            current.PropertyChanged += WorkerChanged;
        rows.Add(current);
        return current;
    }

    public ObservableCollection<SubagentWorkerViewModel> ConversationWorkers { get; } = [];

    public async Task<bool> LoadConversationOverviewAsync(CancellationToken token)
    {
        try
        {
            var activities = (await service.ListActivitiesAsync(ConversationId, token)).ToList();
            if (!activities.Any(item => item.ParentRun.Id == ParentRunId))
                activities.Add(await service.GetActivityAsync(ConversationId, ParentRunId, token));
            ValidateOverview(activities);
            var active = await service.GetActiveParentRunIdAsync(ConversationId, token);
            var canonical = activities.SelectMany(item => item.Workers).GroupBy(item => item.Id)
                .Select(group => group.OrderByDescending(item => item.Revision).ThenByDescending(item => item.LastActivityAt).First()).ToList();
            var parents = activities.ToDictionary(item => item.ParentRun.Id,
                item => new SubagentParentTask("Parent task " + item.ParentRun.Id, item.ParentRun.Status));
            await dispatcher.RunOnUIThreadAsync(() => ApplyOverview(canonical, active, parents, token));
            return !disposed && !token.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception exception)
        {
            await dispatcher.RunOnUIThreadAsync(() => { if (!disposed && !token.IsCancellationRequested) Error = exception.Message; });
            return false;
        }
    }

    private void ValidateOverview(List<SubagentActivity> activities)
    {
        if (activities.Any(item => item.ParentRun.ConversationId != ConversationId
            || item.Workers.Any(worker => worker.ParentConversationId is { } parent ? parent != ConversationId : !activities.Any(parent => parent.ParentRun.Id == worker.ParentRunId))))
            throw new InvalidDataException("Subagent overview ownership changed.");
    }

    private void ApplyOverview(List<SubagentDto> canonical, string? active,
        Dictionary<string, SubagentParentTask> parents, CancellationToken token)
    {
        if (disposed || token.IsCancellationRequested)
            return;

        foreach (var previous in ConversationWorkers.Where(previous => canonical.All(worker => worker.Id != previous.Id)).ToList())
        {
            previous.Dispose();
            ConversationWorkers.Remove(previous);
        }

        foreach (var worker in canonical)
        {
            var model = UpdateWorker(ConversationWorkers, worker, trackChanges: false);
            model.SetActiveParent(active);
            model.SetParentTasks(parents);
        }
    }

    private void WorkerChanged(object? sender, PropertyChangedEventArgs args)
    { if (args.PropertyName is nameof(SubagentWorkerViewModel.StatusLabel) or nameof(SubagentWorkerViewModel.HasError)) Notify(); }
    private void Notify() { OnPropertyChanged(nameof(HasWorkers)); OnPropertyChanged(nameof(NeedsAttention)); OnPropertyChanged(nameof(Label)); }
    public void Dispose()
    {
        disposed = true;
        foreach (var worker in Workers) { worker.PropertyChanged -= WorkerChanged; worker.Dispose(); }
        Workers.Clear();
        foreach (var worker in ConversationWorkers) worker.Dispose();
        ConversationWorkers.Clear();
    }
}
