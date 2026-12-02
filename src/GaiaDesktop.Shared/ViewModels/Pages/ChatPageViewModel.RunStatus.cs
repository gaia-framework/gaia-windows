using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Runs;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public partial class ChatPageViewModel
{
    private ConversationRunMetadata? _runMetadata;
    private string? _runMetadataConversationId;
    private readonly Dictionary<string, RunStatusViewModel> _runStatusRows = [];
    private readonly HashSet<string> _reconnectingRunIds = [];
    private CancellationTokenSource? _runStatusClock;
    private bool _isRunStatusViewVisible;

    private readonly Dictionary<string, ChatMessageViewModel> _pendingStatusMessages = [];

    public bool IsRunStatusViewVisible
    {
        get => _isRunStatusViewVisible;
        set
        {
            if (SetProperty(ref _isRunStatusViewVisible, value))
            {
                UpdateRunStatusActivity();
            }
        }
    }

    private bool CanShowRunStatus => !_isDisposed && IsActiveViewModel && IsRunStatusViewVisible
        && _userSettingsService.Get(UserSettings.ShowRunStatusAndDuration, true);

    private void UpdateRunStatusActivity()
    {
        var conversationId = CurrentConversation?.Id;

        if (_runMetadataConversationId != conversationId)
        {
            _runMetadata?.Dispose();
            _runMetadata = null;
            _runMetadataConversationId = conversationId;
            _runStatusRows.Clear();
            _reconnectingRunIds.Clear();
        }

        if (CanShowRunStatus && !string.IsNullOrWhiteSpace(conversationId) && _runMetadata == null)
        {
            _runMetadata = new ConversationRunMetadata(_runService, conversationId);
            _runMetadata.Changed += RunMetadataChanged;
        }

        _runMetadata?.SetActive(CanShowRunStatus);
        RefreshRunStatusRows();
    }

    private async void RunMetadataChanged(object? sender, EventArgs args)
    {
        try
        {
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (ReferenceEquals(sender, _runMetadata) && !_isDisposed)
                {
                    RefreshRunStatusRows();
                }
            });
        }
        catch (Exception ex)
        {
            _loggerService.Warn($"Optional run status rendering unavailable ({ex.GetType().Name}).");
        }
    }

    private void ObserveRunMetadata(RunMetadataUpdate update)
    {
        var run = update.Run;
        UpdateRunStatusActivity();

        if (update.IsReconnecting == true)
        {
            _reconnectingRunIds.Add(run.Id);
        }
        else if (update.IsReconnecting == false || !RunStatusViewModel.IsActiveRun(run))
        {
            _reconnectingRunIds.Remove(run.Id);
        }

        // Keep the run association even when optional metadata is switched off.
        if (_activeRunAssistantMessage != null && !IsRealtimeCallActive
            && string.IsNullOrEmpty(_activeRunAssistantMessage.RealtimeSessionId)
            && (RunStatusViewModel.IsActiveRun(run) && _currentRunId == null || _currentRunId == run.Id))
        {
            _activeRunAssistantMessage.SourceRunId ??= run.Id;
        }

        _runMetadata?.Observe(run);
        RefreshRunStatusRows();
    }

    private async void OnRunMetadataChanged(object? sender, RunMetadataUpdate update)
    {
        var version = _approvalContextVersion;

        try
        {
            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                if (IsCurrentResponse(version, update.Run.ConversationId))
                {
                    ObserveRunMetadata(update);
                }
            });
        }
        catch (Exception ex)
        {
            _loggerService.Warn($"Optional run status update unavailable ({ex.GetType().Name}).");
        }
    }

    private void RefreshRunStatusRows()
    {
        if (!CanShowRunStatus || _runMetadata == null)
        {
            foreach (var message in Messages)
            {
                message.RunStatus = null;
            }

            _pendingStatusMessages.Clear();
            UpdateVisibleTimeline();
            StopRunStatusClock();
            return;
        }

        var runs = _runMetadata.Snapshot;
        var now = DateTimeOffset.UtcNow;

        foreach (var run in runs)
        {
            if (!_runStatusRows.TryGetValue(run.Id, out var row))
            {
                row = new RunStatusViewModel(run);
                _runStatusRows[run.Id] = row;
            }

            var pendingApproval = Messages.OfType<ToolApprovalMessageViewModel>()
                .Any(approval => approval.RunId == run.Id && approval.CanSubmitDecision);

            row.Update(run, now, pendingApproval, _reconnectingRunIds.Contains(run.Id));
        }

        var anchors = RunStatusAnchors.Find(Messages, runs);

        foreach (var message in Messages)
        {
            message.RunStatus = anchors.TryGetValue(message, out var run) ? _runStatusRows[run.Id] : null;
        }

        var anchoredIds = anchors.Values.Select(run => run.Id).ToHashSet();
        var voiceIds = Messages.Where(message => message.Voice != null || !string.IsNullOrEmpty(message.RealtimeSessionId))
            .Select(message => message.SourceRunId ?? runs.FirstOrDefault(run => run.ResultMessageId == message.Id)?.Id).ToHashSet();
        var pending = runs.Where(run => RunStatusViewModel.IsActiveRun(run) && !anchoredIds.Contains(run.Id)
            && !voiceIds.Contains(run.Id) && !IsRealtimeCallActive).Select(run => _runStatusRows[run.Id]).ToList();

        var pendingIds = pending.Select(row => row.RunId).ToHashSet();
        foreach (var id in _pendingStatusMessages.Keys.Where(id => !pendingIds.Contains(id)).ToArray())
            _pendingStatusMessages.Remove(id);
        foreach (var row in pending)
        {
            if (!_pendingStatusMessages.ContainsKey(row.RunId))
                _pendingStatusMessages.Add(row.RunId, new ChatMessageViewModel { Role = "run-status", RunStatus = row });
        }
        UpdateVisibleTimeline();

        if (Messages.Any(message => message.RunStatus?.NeedsTick == true) || pending.Any(row => row.NeedsTick))
        {
            if (_runStatusClock == null)
            {
                var source = new CancellationTokenSource();
                _runStatusClock = source;
                _ = TickRunStatusAsync(source);
            }
        }
        else
        {
            StopRunStatusClock();
        }
    }

    private async Task TickRunStatusAsync(CancellationTokenSource source)
    {
        var token = source.Token;

        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));

            while (await timer.WaitForNextTickAsync(token))
            {
                await _dispatcherService.RunOnUIThreadAsync(() =>
                {
                    if (token.IsCancellationRequested || !CanShowRunStatus)
                    {
                        return;
                    }

                    foreach (var row in Messages.Select(message => message.RunStatus).OfType<RunStatusViewModel>().Concat(_pendingStatusMessages.Values.Select(message => message.RunStatus!)).Distinct())
                    {
                        if (row.NeedsTick)
                        {
                            row.Tick(DateTimeOffset.UtcNow);
                        }
                    }
                });
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Visible active rows alone own this display timer.
        }
        finally
        {
            source.Dispose();
        }
    }

    private void StopRunStatusClock()
    {
        _runStatusClock?.Cancel();
        _runStatusClock = null;
    }
}
