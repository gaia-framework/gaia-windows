using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Services.Subagents;
using GaiaDesktop.Shared.ViewModels.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private const string AssistantRole = "assistant";

    private ISubagentsService? _subagentsService;
    private CancellationTokenSource? _subagentsLifetime;
    private string? _activeSubagentParentRunId;
    private bool _activeSubagentParentResolved;
    private readonly SemaphoreSlim _subagentsRefreshGate = new(1, 1);
    private readonly Dictionary<string, SubagentActivityMessageViewModel> _subagentActivities = [];
    public System.Collections.ObjectModel.ObservableCollection<SubagentActivityMessageViewModel> SubagentTaskGroups { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<SubagentWorkerViewModel> ConversationSubagents { get; } = [];
    public bool HasConversationSubagents => ConversationSubagents.Count > 0 || SubagentTaskGroups.Any(row => row.Team != null);
    public string ConversationSubagentSummary => $"{ConversationSubagents.Count} subagent{(ConversationSubagents.Count == 1 ? "" : "s")} shown from recent tasks";
    private string _subagentError = "";
    private AsyncRelayCommand? _refreshSubagentsCommand;
    public IAsyncRelayCommand RefreshSubagentsCommand => _refreshSubagentsCommand ??= new AsyncRelayCommand(RefreshSubagentsSafelyAsync);
    public string SubagentError { get => _subagentError; private set { SetProperty(ref _subagentError, value); OnPropertyChanged(nameof(HasSubagentError)); } }
    public bool HasSubagentError => !string.IsNullOrWhiteSpace(SubagentError);

    private async Task StartSubagentRecoveryAsync()
    {
        StopSubagentRecovery();
        if (_subagentsService == null || string.IsNullOrEmpty(CurrentConversation.Id)) return;
        _subagentsLifetime = new();
        var source = _subagentsLifetime;
        var conversationId = CurrentConversation.Id;
        await RefreshSubagentsSafelyAsync();
        _ = RecoverSubagentsPeriodicallyAsync(conversationId, source);
    }

    private async Task RecoverSubagentsPeriodicallyAsync(string conversationId, CancellationTokenSource source)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (await timer.WaitForNextTickAsync(source.Token))
            {
                if (CurrentConversation.Id != conversationId || _isDisposed) return;
                await RefreshSubagentsSafelyAsync();
                timer.Period = IsTyping || _subagentActivities.Values.SelectMany(activity => activity.Workers)
                    .Any(worker => worker.StatusLabel is "Working" or "Queued" or "Waiting" or "Needs approval" or "Confirming decision")
                    ? TimeSpan.FromSeconds(3) : TimeSpan.FromSeconds(15);
            }
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            // Stopping recovery cancels the pending delay or request.
        }
        finally { source.Dispose(); }
    }

    private async Task RefreshSubagentsSafelyAsync()
    {
        var service = _subagentsService;
        var source = _subagentsLifetime;
        var conversationId = CurrentConversation.Id;
        if (service == null || source == null || source.IsCancellationRequested || string.IsNullOrEmpty(conversationId)) return;
        // A busy gate skips this refresh. Only the requests inside the gate use the conversation lifetime.
        if (!await _subagentsRefreshGate.WaitAsync(0, CancellationToken.None)) return;
        try
        {
            var activities = await service.ListActivitiesAsync(conversationId, source.Token);
            var resolveActiveParent = CurrentConversation.Delegation?.Enabled == true;
            var activeParentRunId = resolveActiveParent
                ? await service.GetActiveParentRunIdAsync(conversationId, source.Token) : null;
            activities = await IncludeActiveTeamAsync(activities, service, activeParentRunId, conversationId, source);
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (source.IsCancellationRequested || CurrentConversation.Id != conversationId || _isDisposed) return;
                _activeSubagentParentRunId = activeParentRunId;
                _activeSubagentParentResolved = resolveActiveParent;
                ApplySubagentActivities(activities);
                SubagentError = "";
                SynchronizeTimelineMessages();
            });
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            // The newer conversation owns the worker list.
        }
        catch (Exception error)
        {
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (!source.IsCancellationRequested && CurrentConversation.Id == conversationId && !_isDisposed) SubagentError = error.Message;
            });
        }
        finally { _subagentsRefreshGate.Release(); }
    }

    private async Task<IReadOnlyList<SubagentActivity>> IncludeActiveTeamAsync(IReadOnlyList<SubagentActivity> activities,
        ISubagentsService service, string? activeParentRunId, string conversationId, CancellationTokenSource source)
    {
        if (activeParentRunId != null && CurrentConversation.Delegation?.Mode == "team"
            && activities.All(item => item.ParentRun.Id != activeParentRunId))
        {
            var active = await service.GetActivityAsync(conversationId, activeParentRunId, source.Token);
            if (active.TeamMode) activities = [active, .. activities];
        }

        return activities;
    }

    private void ApplySubagentActivities(IReadOnlyList<SubagentActivity> activities)
    {
        var activeParentId = _activeSubagentParentResolved ? _activeSubagentParentRunId
            : activities.FirstOrDefault(activity => activity.ParentRun.SubagentId == null && activity.ParentRun.Status is "queued" or "running")?.ParentRun.Id;
        var current = activities.Select(activity => activity.ParentRun.Id).ToHashSet();
        foreach (var removed in _subagentActivities.Keys.Where(id => !current.Contains(id)).ToList())
        {
            var removedRow = _subagentActivities[removed];
            SubagentTaskGroups.Remove(removedRow);
            ClearSubagentWorkers(removedRow);
            _subagentActivities.Remove(removed);
        }
        foreach (var activity in activities)
        {
            UpdateParentActivity(activity, activeParentId);
        }
        var parents = _subagentActivities.ToDictionary(pair => pair.Key,
            pair => new SubagentParentTask(pair.Value.ParentTitle, pair.Value.ParentStatus));
        foreach (var row in _subagentActivities.Values)
            foreach (var worker in row.Workers)
            {
                worker.SetInspectionParent(row.ParentRunId);
                worker.SetParentTasks(parents);
            }

        UpdateConversationWorkers(activities, parents, activeParentId);
        OnPropertyChanged(nameof(HasConversationSubagents));
        OnPropertyChanged(nameof(ConversationSubagentSummary));
    }

    private void UpdateConversationWorkers(IReadOnlyList<SubagentActivity> activities,
        IReadOnlyDictionary<string, SubagentParentTask> parents, string? activeParentId)
    {
        var canonical = activities.SelectMany(activity => activity.Workers).GroupBy(worker => worker.Id)
            .Select(group => group.OrderByDescending(worker => worker.Revision)
                .ThenByDescending(worker => worker.LastActivityAt).ThenByDescending(worker => worker.UpdatedAt)
                .ThenByDescending(worker => worker.State switch { "closed" => 2, "closing" => 1, _ => 0 }).First()).ToList();
        foreach (var removed in ConversationSubagents.Where(worker => !canonical.Any(item => item.Id == worker.Id)).ToList())
        {
            removed.Dispose();
            ConversationSubagents.Remove(removed);
        }

        foreach (var worker in canonical)
        {
            var existing = FindOrAddWorker(ConversationSubagents, worker);
            existing.SetActiveParent(activeParentId);
            existing.SetParentTasks(parents);
            existing.Update(worker);
            RefreshExpandedWorker(existing, changed: false);
        }
    }

    private void UpdateParentActivity(SubagentActivity activity, string? activeParentId)
    {
        if (!_subagentActivities.TryGetValue(activity.ParentRun.Id, out var row))
        {
            _subagentActivities[activity.ParentRun.Id] = row = new(activity.ParentRun.Id) { ConversationId = CurrentConversation.Id ?? "", Role = AssistantRole };
            SubagentTaskGroups.Add(row);
        }
        row.ResultMessageId = activity.ParentRun.ResultMessageId;
        row.TriggerMessageId = activity.ParentRun.TriggerMessageId;
        var trigger = Messages.FirstOrDefault(message => message.Id == row.TriggerMessageId);
        row.UpdateParent(trigger == null ? null : string.Join(" ", trigger.Content.Where(item => item.Type == "text").Select(item => item.Text)), activity.ParentRun.Status,
            activity.Workers.Select(worker => (DateTimeOffset?)worker.CreatedAt).Where(time => time != default(DateTimeOffset)).Min());
        row.SetTeam(activity.TeamMode ? new(row.ParentRunId, activity.Team?.Objective ?? row.ParentTitle,
            activity.Team?.Status ?? row.ParentStatus, activity.Team != null) : null);

        foreach (var worker in activity.Workers)
        {
            var existing = FindOrAddWorker(row.Workers, worker);
            existing.SetActiveParent(activeParentId);
            var changed = worker.Revision != existing.ResourceRevision || worker.LastActivityAt != existing.LastActivityAt;
            existing.Update(worker);
            RefreshExpandedWorker(existing, changed);
        }

        foreach (var existing in row.Workers.Where(candidate => !activity.Workers.Any(worker => worker.Id == candidate.Id)).ToList())
        {
            existing.Dispose();
            row.Workers.Remove(existing);
        }
    }

    private SubagentWorkerViewModel FindOrAddWorker(System.Collections.ObjectModel.ObservableCollection<SubagentWorkerViewModel> workers, Gaia.Sdk.Contracts.Dto.Subagents.SubagentDto worker)
    {
        var existing = workers.FirstOrDefault(item => item.Id == worker.Id);
        if (existing != null) return existing;

        var added = CreateSubagentWorker(worker);
        workers.Add(added);
        return added;
    }

    private static void RefreshExpandedWorker(SubagentWorkerViewModel worker, bool changed)
    {
        if (worker.IsExpanded && !worker.RefreshCommand.IsRunning && (changed || worker.NeedsDetailRefresh || worker.HasError))
            worker.RefreshCommand.Execute(null);
    }

    private SubagentWorkerViewModel CreateSubagentWorker(Gaia.Sdk.Contracts.Dto.Subagents.SubagentDto worker) =>
        new(worker, _subagentsService!, _chatMessageViewModelFactory, _dispatcherService, _windowsService, RefreshExpiredMediaUrlsAsync, ConfigureMessageActions);

    private List<ChatMessageViewModel> AddSubagentsToTimeline(List<ChatMessageViewModel> visible)
    {
        var anchored = new Dictionary<ChatMessageViewModel, List<SubagentActivityMessageViewModel>>();
        foreach (var row in _subagentActivities.Values)
        {
            var index = FindSubagentAnchor(visible, row);
            if (index >= 0)
            {
                if (!anchored.TryGetValue(visible[index], out var activities))
                    anchored[visible[index]] = activities = [];
                activities.Add(row);
            }
            else visible.Add(row); // Active or historical work without a visible parent reply.
        }
        foreach (var message in visible)
            message.SubagentActivities = anchored.TryGetValue(message, out var activities) ? activities : [];
        return visible;
    }

    private static int FindSubagentAnchor(List<ChatMessageViewModel> visible, SubagentActivityMessageViewModel row)
    {
        if (!string.IsNullOrEmpty(row.ResultMessageId))
        {
            var result = visible.FindLastIndex(message => message.Role == AssistantRole && message.Id == row.ResultMessageId);
            if (result >= 0) return result;
        }

        var parent = visible.FindLastIndex(message => message.Role == AssistantRole && message.SourceRunId == row.ParentRunId);
        return parent >= 0 ? parent : FindLiveAcknowledgement(visible, row.TriggerMessageId);
    }

    private static int FindLiveAcknowledgement(List<ChatMessageViewModel> visible, string? triggerMessageId)
    {
        if (string.IsNullOrWhiteSpace(triggerMessageId)) return -1;
        var triggerIndex = visible.FindIndex(message => message.Id == triggerMessageId && message.Role == "user");
        if (triggerIndex < 0 || visible[triggerIndex].Voice?.SessionId is not { Length: > 0 } sessionId) return -1;
        for (var index = triggerIndex + 1; index < visible.Count; index++)
        {
            var message = visible[index];
            if (message.Role == "user") break;
            if (message.Role == AssistantRole && message.Voice?.Kind == "spoken" && message.Voice.SessionId == sessionId)
                return index;
        }
        return -1;
    }

    private void StopSubagentRecovery()
    {
        _subagentsLifetime?.Cancel();
        // Cancellation callbacks may still inspect their source; each context remains independently fenced.
        _subagentsLifetime = null;
        _activeSubagentParentRunId = null;
        _activeSubagentParentResolved = false;
        foreach (var row in _subagentActivities.Values)
        {
            ClearSubagentWorkers(row);
        }
        _subagentActivities.Clear();
        SubagentTaskGroups.Clear();
        foreach (var worker in ConversationSubagents) worker.Dispose();
        ConversationSubagents.Clear();
        OnPropertyChanged(nameof(HasConversationSubagents));
        OnPropertyChanged(nameof(ConversationSubagentSummary));
        foreach (var message in Messages.Concat(TimelineMessages)) message.SubagentActivity = null;
        SubagentError = "";
    }

    private static void ClearSubagentWorkers(SubagentActivityMessageViewModel row)
    {
        foreach (var worker in row.Workers) worker.Dispose();
        row.Workers.Clear();
    }
}
