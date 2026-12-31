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
    private bool _inlineCompanion;
    private ChatMessageViewModel? _companionAnchor;
    private long _finishUntil;

    public RunStatusViewModel? CompanionStatus { get; private set; }
    private bool _trackCompanion;
    private object? _expressiveConsent;
    public bool CompanionDialogueEligible { get; private set; }

    public void SetCompanionMode(bool track, bool expressive, bool inline = false)
    {
        _trackCompanion = track;
        _expressiveConsent = expressive ? _expressiveConsent ?? new object() : null;
        if (!expressive) CompanionDialogueEligible = false;
        if (!track) CompanionStatus = null;
        _inlineCompanion = inline;
        if (!inline) _finishUntil = 0;
        UpdateCompanionAnchor();
    }

    public string? CompanionToolActivity
    {
        get
        {
            var tool = _activeRunAssistantMessage?.Content?.LastOrDefault(item => item.Type == "tool_invocation");
            return Companion.CompanionDirector.ToolActivity(tool?.Status, tool?.FunctionName);
        }
    }

    // Share the first visible run segment with normal status. Before the
    // server assigns an ID, the temporary assistant owns the same slot.
    private void UpdateCompanionAnchor()
    {
        if (!_inlineCompanion && _companionAnchor == null) return;

        var run = CompanionStatus;
        var finishing = run?.IsCompleted == true && Environment.TickCount64 < _finishUntil;
        var visible = _inlineCompanion && !_isDisposed && !IsRealtimeCallActive &&
            (finishing || HasCompanionWork && (run == null || run.IsActive));
        var next = visible ? FindCompanionAnchor(run) : null;

        if (ReferenceEquals(next, _companionAnchor)) return;
        if (_companionAnchor != null) _companionAnchor.HasCompanion = false;
        _companionAnchor = next;
        if (next != null) next.HasCompanion = true;
    }

    private ChatMessageViewModel? FindCompanionAnchor(RunStatusViewModel? run)
    {
        ChatMessageViewModel? next = null;
        if (run != null)
        {
            next = Messages.FirstOrDefault(message => message.IsTimelineVisible && message.RunStatus?.RunId == run.RunId)
                ?? Messages.FirstOrDefault(message => message.IsTimelineVisible && !message.IsUser &&
                    message.SourceRunId == run.RunId && message.Voice == null && string.IsNullOrEmpty(message.RealtimeSessionId));
        }

        if (next == null && _activeRunAssistantMessage is { IsTimelineVisible: true } active && Messages.Contains(active))
            next = active;

        if (next == null && run != null)
            _pendingStatusMessages.TryGetValue(run.RunId, out next);

        return next;
    }

    private async Task FinishInlineAsync(RunStatusViewModel status)
    {
        var until = _finishUntil = Environment.TickCount64 + 1200;
        // The run clock stops on completion. The final pose has its own deadline.
        await Task.Delay(1200, CancellationToken.None);
        if (_isDisposed || until != _finishUntil || !ReferenceEquals(status, CompanionStatus)) return;

        _finishUntil = 0;
        UpdateCompanionAnchor();
    }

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
        RenderTimings?.Observe(update);
        if (_conversationRecoveryOwnsTyping && _pausedRun?.RunId == run.Id && RunStatusViewModel.IsActiveRun(run)
            && !RunPauseDto.IsPaused(run.Status, run.StatusDetail) && run.StatusDetail != "cancelling")
        {
            _pausedRun = null;
            RunPauseMessage = "";
            SetTyping(true, resuming: true);
        }

        UpdateCompanionStatus(run, update);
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

    private void UpdateCompanionStatus(RunDto run, RunMetadataUpdate update)
    {
        if (_trackCompanion && !IsRealtimeCallActive && (RunStatusViewModel.IsActiveRun(run) || CompanionStatus?.RunId == run.Id)
            && string.IsNullOrEmpty(run.ParentRunId))
        {
            if (CompanionStatus?.RunId != run.Id) CompanionStatus = new(run);
            var wasActive = CompanionStatus.IsActive;
            CompanionStatus.Update(run, DateTimeOffset.UtcNow, IsCompanionWaiting, update.IsReconnecting == true);
            if (wasActive && CompanionStatus.IsCompleted && _companionAnchor != null)
                _ = FinishInlineAsync(CompanionStatus);
            OnPropertyChanged(nameof(CompanionStatus));
        }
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

    public async Task InitializeInspectorAsync()
    {
        if (Inspector == null)
            return;

        await Inspector.InitializeAsync();
        OnPropertyChanged(nameof(CanInspectConversation));
        if (Inspector.Valid)
            RefreshRunStatusRows();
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
        var showInspection = Inspector?.Valid == true;
        var now = DateTimeOffset.UtcNow;

        UpdateRunStatusRows(runs, now, showInspection);

        var anchors = RunStatusAnchors.Find(Messages, runs);

        foreach (var message in Messages)
        {
            message.RunStatus = anchors.TryGetValue(message, out var run) ? _runStatusRows[run.Id] : null;
        }

        var anchoredIds = anchors.Values.Select(run => run.Id).ToHashSet();
        var voiceIds = Messages.Where(message => message.Voice != null || !string.IsNullOrEmpty(message.RealtimeSessionId))
            .Select(message => message.SourceRunId ?? runs.FirstOrDefault(run => run.ResultMessageId == message.Id)?.Id).ToHashSet();
        var triggers = showInspection
            ? Messages.Where(message => message.IsUser).Select(message => message.Id).ToHashSet()
            : null;
        var pending = runs.Where(run => !anchoredIds.Contains(run.Id) && !voiceIds.Contains(run.Id)
                && !IsRealtimeCallActive && RunStatusAnchors.NeedsStandaloneRow(run, triggers))
            .Select(run => _runStatusRows[run.Id]).ToList();

        var pendingIds = pending.Select(row => row.RunId).ToHashSet();
        foreach (var id in _pendingStatusMessages.Keys.Where(id => !pendingIds.Contains(id)).ToArray())
            _pendingStatusMessages.Remove(id);
        foreach (var row in pending.Where(row => !_pendingStatusMessages.ContainsKey(row.RunId)))
        {
            _pendingStatusMessages.Add(row.RunId, new ChatMessageViewModel { Role = "run-status", RunStatus = row });
        }
        UpdateVisibleTimeline();

        UpdateRunStatusClock(pending);
    }

    private void UpdateRunStatusClock(List<RunStatusViewModel> pending)
    {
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

    private void UpdateRunStatusRows(IReadOnlyList<RunDto> runs, DateTimeOffset now, bool showInspection)
    {
        foreach (var run in runs)
        {
            if (!_runStatusRows.TryGetValue(run.Id, out var row))
            {
                row = new RunStatusViewModel(run);
                _runStatusRows[run.Id] = row;
            }

            var pendingApproval = Messages.OfType<ToolApprovalMessageViewModel>()
                .Any(approval => approval.RunId == run.Id && approval.IsPending);

            row.ShowInspection = showInspection;
            row.Update(run, now, pendingApproval, _reconnectingRunIds.Contains(run.Id));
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
