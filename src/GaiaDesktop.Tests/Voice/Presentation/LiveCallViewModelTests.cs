using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Common;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Voice;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed partial class LiveCallViewModelTests
{
    private static Task<bool> RefreshOnce(LiveCallViewModel model) =>
        (Task<bool>)typeof(LiveCallViewModel).GetMethod("RefreshSavedStateAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(model, [CancellationToken.None])!;

    [Fact]
    public async Task HungUpCallStopsPollingAfterFinalReadOrExpiredAuthorizationWithoutAffectingActiveCall()
    {
        var closed = new HistoryData { SessionStatus = "closed", TaskIds = [] };
        var expired = new HistoryData { ReadFailure = new HttpRequestException("Expired", null, System.Net.HttpStatusCode.Unauthorized) };
        var denied = new HistoryData { ReadFailure = new Gaia.Sdk.Core.GaiaApiException("Denied", System.Net.HttpStatusCode.Forbidden) };
        var active = new HistoryData { SessionStatus = "active", TaskIds = [] };
        var interrupted = new HistoryData { ReadFailure = expired.ReadFailure, TaskIds = [] };
        var recovery = new RecoveringSession();
        using var audio = new Audio();
        using var finished = new LiveCallViewModel(new Dispatcher(), audio, closed);
        using var unauthorized = new LiveCallViewModel(new Dispatcher(), audio, expired);
        using var forbidden = new LiveCallViewModel(new Dispatcher(), audio, denied);
        using var running = new LiveCallViewModel(new Dispatcher(), audio, active);
        using var recovering = new LiveCallViewModel(new Dispatcher(), audio, interrupted);
        foreach (var model in new[] { finished, unauthorized, forbidden, recovering, running })
        {
            model.Begin(model == recovering ? recovery : new Session());
            await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
            if (model != running && model != recovering) model.StopAudio();
        }

        // Drive the real 2 s timers through three rounds. The active call gives us
        // a positive control so a stalled scheduler cannot pass this test.
        await active.ThirdRead.Task.WaitAsync(TimeSpan.FromSeconds(12));
        Assert.True(running.Ready);
        Assert.Equal(1, closed.RecordingReads);
        Assert.Equal(1, expired.RecordingReads);
        Assert.Equal(1, denied.RecordingReads);
        Assert.Equal(1, interrupted.RecordingReads);
        Assert.True(recovering.Ready);
        Assert.Equal("Expired", unauthorized.Error);
        Assert.Equal("Denied", forbidden.Error);
        await finished.ReplayCommand.ExecuteAsync(Assert.Single(finished.Recordings));
        Assert.Equal("s:recording", closed.Played);
        recovery.Recover();
        interrupted.ReadFailure = null;
        await recovering.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        await interrupted.SuccessfulRead.Task.WaitAsync(TimeSpan.FromSeconds(6));
        Assert.True(recovering.Ready);
        Assert.Equal(2, interrupted.RecordingReads);
    }

    [Fact]
    public async Task LiveRefreshRetainsRecoveryAndRequiresFreshTerminalSnapshotAfterHangup()
    {
        using var audio = new Audio();
        var data = new HistoryData { SessionStatus = "closed", TaskIds = [] };
        using var model = new LiveCallViewModel(new Dispatcher(), audio, data);
        var session = new RecoveringSession();
        model.Begin(session);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        Assert.True(await RefreshOnce(model));
        session.Recover();
        Assert.Equal("Reconnecting", model.Status);
        Assert.True(await RefreshOnce(model));
        data.Wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var beforeHangup = RefreshOnce(model);
        model.StopAudio();
        data.Wait.SetResult();
        Assert.True(await beforeHangup);
        data.SessionStatus = "closing";
        Assert.True(await RefreshOnce(model));
        data.SessionStatus = "failed";
        data.RecordingStatus = "finalizing";
        Assert.True(await RefreshOnce(model));
        data.RecordingStatus = "available";
        Assert.False(await RefreshOnce(model));
    }

    [Fact]
    public async Task ClosedHistoryKeepsRefreshingPendingTasksAndChildrenUntilBothFinish()
    {
        using var audio = new Audio();
        var data = new HistoryData { SessionStatus = "closed" };
        var children = new VoiceSubagentTestService();
        children.Worker.ParentRunId = "run";
        using var model = new LiveCallViewModel(new Dispatcher(), audio, data, clipboard: new VoiceSubagentTestClipboard(),
            subagents: children, messageFactory: new VoiceSubagentTestFactory());
        await model.OpenHistoryAsync("saved", "conversation");
        Assert.True(await RefreshOnce(model));
        data.TaskStatus = "completed";
        Assert.True(await RefreshOnce(model));
        Assert.False(Assert.Single(model.Tasks).Active);
        children.ActivityForParent = parent => new(new() { Id = parent, ConversationId = "conversation", Status = "completed" }, []);
        Assert.False(await RefreshOnce(model));
    }

    [Fact]
    public async Task InsightOffersBindToOneEligibleManagedSessionAndStopForRecording()
    {
        using var audio = new Audio();
        var coordinator = new Offers();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null, coordinator);
        var ready = Event(new { type = "voice.session.ready", recording = new { allowed = true } });
        model.Begin(new Session());
        await model.ApplyAsync(ready);
        model.Begin(new Session(), "different");
        await model.ApplyAsync(ready);
        Assert.Equal(0, coordinator.Starts);

        model.Begin(new Session(), "conversation");
        await model.ApplyAsync(ready);
        Assert.True(coordinator.Speaking);
        await model.ApplyAsync(Event(new { type = "voice.recording.updated", fullCallActive = true }));
        Assert.False(coordinator.Speaking);
        await model.ApplyAsync(ready);
        Assert.Equal(1, coordinator.Starts);
    }

    private sealed class Offers : IVoiceCallCoordinator
    {
        public bool IsActive => true;

        public int Starts { get; private set; }

        public bool Speaking { get; private set; }

        public Action<InsightBriefingRequest?>? Display { get; private set; }

        public void StartInsightOffer(string conversationId, string sessionId, IAudioSessionService audio,
            Action<InsightBriefingRequest?> display, CancellationToken token)
        {
            Display = display;
            StartInsightOffer(conversationId, sessionId, audio, token);
        }

        public void StartInsightOffer(string conversationId, string sessionId, IAudioSessionService audio, CancellationToken token)
        {
            Starts++;
            Speaking = true;
        }

        public void CancelInsightOffer()
        {
            Display?.Invoke(null);
            Speaking = false;
        }

        public Task AcquireAsync(object owner, Func<Task> stop, CancellationToken token) => Task.CompletedTask;

        public void Release(object owner) { }
    }

    [Fact]
    public async Task ChildReviewCapabilityRequiresDependenciesAndAcceptedAttentionSurvivesEndCall()
    {
        using var audio = new Audio();
        var data = new HistoryData { ConversationId = "conversation" };
        using var legacy = new LiveCallViewModel(new Dispatcher(), audio, data);
        Assert.False(legacy.SupportsSubagents);
        var children = new VoiceSubagentTestService();
        children.Worker.ParentRunId = "run";
        using var model = new LiveCallViewModel(new Dispatcher(), audio, data, clipboard: new VoiceSubagentTestClipboard(),
            subagents: children, messageFactory: new VoiceSubagentTestFactory());
        Assert.True(model.SupportsSubagents);
        await model.OpenHistoryAsync("saved", "conversation");
        var task = Assert.Single(model.Tasks);
        await task.Subagents!.RefreshAsync(CancellationToken.None);
        Assert.True(task.NeedsAttention);
        Assert.Contains("Needs attention", model.ActivityLabel);
        Assert.Equal(("conversation", "run"), children.Requested);
        model.StopAudio();
        Assert.Same(task, Assert.Single(model.Tasks));
        Assert.True(task.Subagents.NeedsAttention);
        Assert.Equal(0, data.Decisions);
        model.Begin(new Session());
        Assert.Empty(model.Tasks);
        Assert.Empty(task.Subagents.Workers);
    }

    [Fact]
    public async Task FailedParentReadDoesNotStarveItsChildrenOrLaterAcceptedTasks()
    {
        using var audio = new Audio();
        var data = new HistoryData { TaskIds = ["run", "second"], FailedTask = "run" };
        var children = new VoiceSubagentTestService
        {
            ActivityForParent = parent => new(new() { Id = parent, ConversationId = "conversation", Status = "running" },
                [new() { Id = "child-" + parent, ParentRunId = parent, ConversationId = "child-chat", State = "open", Revision = 1,
                    CurrentRunId = "child-run", CurrentRunStatus = "running", CurrentRunStatusDetail = "waiting_for_approval" }]),
        };
        using var model = new LiveCallViewModel(new Dispatcher(), audio, data, clipboard: new VoiceSubagentTestClipboard(),
            subagents: children, messageFactory: new VoiceSubagentTestFactory());
        await model.OpenHistoryAsync("saved", "conversation");
        Assert.Equal(["run", "second"], data.TaskReads);
        Assert.Equal(2, children.Reads);
        Assert.All(model.Tasks, task => Assert.True(task.Subagents!.NeedsAttention));
        Assert.Contains("Parent unavailable", model.Error);
        data.TaskReads.Clear();
        var refresh = typeof(LiveCallViewModel).GetMethod("RefreshSavedStateAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        await (Task)refresh.Invoke(model, [CancellationToken.None])!;
        Assert.Equal(["run", "second"], data.TaskReads);
        Assert.Equal(4, children.Reads);
        Assert.Equal(0, audio.Starts);
        using var cancelled = new CancellationTokenSource();
        data.BeforeTaskRead = () => cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => (Task)refresh.Invoke(model, [cancelled.Token])!);
        Assert.Equal(4, children.Reads);
    }

    [Fact]
    public async Task NonfatalServerNoticeKeepsCaptureActiveUntilLocalStaleAudioFailure()
    {
        using var audio = new Audio();
        var session = new Session();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(session);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        var stops = audio.Stops;
        await model.ApplyAsync(Event(new { type = "voice.error", code = "live_provider_error", message = "Provider notice", fatal = false }));

        Assert.True(model.Ready);
        Assert.Equal(stops, audio.Stops);
        Assert.Equal(0, session.Closes);
        Assert.Equal("Provider notice", model.Error);
        audio.Fail(new VoiceCaptureDeliveryException("capture_stale_audio", 2, 174.7));
        await session.CloseObserved.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(model.Ready);
        Assert.True(audio.Stops > stops);
        Assert.Equal(1, session.Closes);
        Assert.Equal("Stale microphone audio was discarded.", model.Error);
    }

    [Fact]
    public async Task FatalServerErrorStopsCaptureWithoutBeingReportedAsLocalStaleAudio()
    {
        using var audio = new Audio();
        var session = new Session();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(session);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        var stops = audio.Stops;
        await model.ApplyAsync(Event(new { type = "voice.error", code = "live_provider_error", message = "Provider failed", fatal = true }));

        Assert.False(model.Ready);
        Assert.True(audio.Stops > stops);
        Assert.Equal(0, session.Closes);
        Assert.Equal("Provider failed", model.Error);
    }

    [Fact]
    public async Task FirstCaptureFailureStopsLocallyClosesOnceAndSurvivesCleanupFailure()
    {
        using var audio = new Audio();
        var session = new Session
        {
            CloseError = new IOException("later cleanup error")
        };
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(session);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        audio.Fail(new InvalidOperationException("First microphone failure."));
        audio.Fail(new InvalidOperationException("Repeated failure."));
        await session.CloseObserved.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await model.ApplyAsync(Event(new { type = "voice.session.closed" }));

        Assert.Equal(1, session.Closes);
        Assert.True(audio.Muted);
        Assert.True(audio.Stops > 0);
        Assert.False(model.Ready);
        Assert.Equal("First microphone failure.", model.Error);
        Assert.True(model.Enabled);
        model.Begin(new Session());

        Assert.Empty(model.Error);
    }

    [Fact]
    public void BeginningAnotherSessionClearsTheBoundTranscriptBeforeItsFirstCaption()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(new Session());
        var caption = new VoiceCaptionViewModel("prior", "user");
        caption.Apply(1, "Previous session");
        model.Captions.Add(caption);
        var preview = model.CaptionText;
        Assert.NotEmpty(preview);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.CaptionText)) preview = model.CaptionText;
        };

        model.Begin(null);
        model.Begin(new Session());

        Assert.Empty(model.Captions);
        Assert.Empty(preview);
    }

    [Fact]
    public async Task QueuedOldFailureCannotStopOrOverwriteNewGeneration()
    {
        using var audio = new Audio();
        var dispatcher = new PendingDispatcher();
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        var old = new Session();
        var replacement = new Session();
        model.Begin(old);

        var method = typeof(LiveCallViewModel).GetMethod("FailAudioAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var failure = (Task)method.Invoke(model, [new InvalidOperationException("old capture error")])!;

        Assert.Single(dispatcher.Pending);
        model.Begin(replacement);
        dispatcher.Drain();
        await failure.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(0, old.Closes);
        Assert.Equal(0, replacement.Closes);
        Assert.Empty(model.Error);
        Assert.Equal("Connecting", model.Status);
    }

    private sealed class PendingDispatcher : IDispatcherService
    {
        public Queue<Action> Pending { get; } = new();

        public Task RunOnUIThreadAsync(Action action)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending.Enqueue(() =>
            {
                action();
                done.TrySetResult();
            });

            return done.Task;
        }

        public void Drain()
        {
            while (Pending.TryDequeue(out var action))
                action();
        }
    }

    [Fact]
    public async Task SavedSessionLoadsRecordingsAndTasksWithoutStartingCaptureOrCreatingCaptions()
    {
        using var audio = new Audio();
        var data = new HistoryData();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, data);
        await model.OpenHistoryAsync("saved", "conversation");

        Assert.True(model.History);
        Assert.True(model.Enabled);
        Assert.False(model.Ready);
        Assert.False(model.ShowCallControls);
        Assert.Equal(0, audio.Starts);
        Assert.Empty(model.Captions);
        Assert.Equal("awaiting_approval", Assert.Single(model.Tasks).Status);

        var recording = Assert.Single(model.Recordings);
        await model.ReplayCommand.ExecuteAsync(recording);

        Assert.Equal("saved:recording", data.Played);
        await model.ReplayAllCommand.ExecuteAsync("assistant");

        Assert.Equal("saved:assistant", data.Played);
        model.CloseHistoryCommand.Execute(null);

        Assert.False(model.Enabled);
        Assert.Empty(model.Recordings);
        Assert.Empty(model.Tasks);
        Assert.Equal(0, data.Decisions);
    }

    [Fact]
    public async Task ForeignHistoryAndLateHistoryResponsesNeverReplaceAnotherCall()
    {
        using var audio = new Audio();
        var data = new HistoryData
        {
            ConversationId = "foreign"
        };
        using var model = new LiveCallViewModel(new Dispatcher(), audio, data);
        await model.OpenHistoryAsync("saved", "conversation");

        Assert.Contains("does not belong", model.Error);
        Assert.Null(model.SessionId);
        Assert.Empty(model.Recordings);
        data.ConversationId = "conversation";
        data.Wait = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var loading = model.OpenHistoryAsync("saved", "conversation");
        model.Begin(new Session());
        data.Wait.SetResult();
        await loading;

        Assert.False(model.History);
        Assert.Equal("Connecting", model.Status);
        Assert.Null(model.SessionId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.OpenHistoryAsync("saved", "conversation"));
    }

    [Fact]
    public async Task CaptionsKeepIndependentStableRowsAndIgnoreOldRevisionsDuringOverlap()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "conversation.entry.added", entry = new { id = "user", speaker = "user", revision = 1, text = "Can " } }));

        var first = Assert.Single(model.Captions);
        await model.ApplyAsync(Event(new { type = "conversation.entry.added", entry = new { id = "assistant", speaker = "assistant", revision = 1, text = "Sure" } }));
        await model.ApplyAsync(Event(new { type = "conversation.entry.updated", entry = new { id = "user", speaker = "user", revision = 3, text = "Can you check?" } }));
        await model.ApplyAsync(Event(new { type = "conversation.entry.updated", entry = new { id = "user", speaker = "user", revision = 2, text = "Can you" } }));

        Assert.Same(first, model.Captions[0]);
        Assert.Equal("Can you check?", first.Text);
        Assert.Equal("Sure", model.Captions[1].Text);
        Assert.Equal(0, audio.Clears); // Natural overlap never clears output.
    }

    [Fact]
    public async Task MuteIsLocalBeforeAcknowledgmentAndRecordingStartsOff()
    {
        using var audio = new Audio();
        var session = new Session();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(session);

        Assert.False(model.RecordingCommand.CanExecute(null));
        await model.ApplyAsync(Event(new { type = "voice.session.ready", sessionId = "s", recording = new { allowed = true } }));

        Assert.True(model.ShowRecordingControl);
        Assert.False(model.ShowSavedAudio);
        Assert.False(model.Input.HasImages);
        Assert.False(model.Input.RemoveCommand.CanExecute(null));
        Assert.Equal("Record full call", model.RecordingLabel);
        session.Mute = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var muting = model.MicrophoneCommand.ExecuteAsync(null);

        Assert.True(audio.Muted);
        Assert.False(muting.IsCompleted);
        session.Mute.SetResult();
        await muting;
        await model.RecordingCommand.ExecuteAsync(null);

        Assert.True(session.RecordingRequested);
        Assert.Equal("Record full call", model.RecordingLabel); // Only server acceptance changes recording state.
        await model.ApplyAsync(Event(new { type = "voice.recording.updated", fullCallActive = true, status = "active" }));

        Assert.Equal("Stop full-call recording", model.RecordingLabel);
        Assert.Equal("active", model.RecordingStatus);
        Assert.False(session.RecordingToken.IsCancellationRequested);

        model.Begin(null);
        Assert.True(session.RecordingToken.IsCancellationRequested);
        Assert.False(model.ShowRecordingControl);
        Assert.True(model.ShowSavedAudio);
    }

    [Theory]
    [InlineData(false, "Record full call", "Off")]
    [InlineData(true, "Stop full-call recording", "active")]
    public async Task ReadyReflectsAuthoritativeRecordingWithoutSendingAnotherCommand(bool active, string label, string status)
    {
        using var audio = new Audio();
        var session = new Session();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(session);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", sessionId = "s", restoredContext = true, recording = new { allowed = true, fullCallActive = active } }));

        Assert.Equal(label, model.RecordingLabel);
        Assert.Equal(status, model.RecordingStatus);
        Assert.False(session.RecordingRequested);
    }

    [Fact]
    public async Task FinalRtcReportSnapshotsBeforeLocalStopAndHonorsCallerCancellation()
    {
        using var audio = new Audio();
        using var factory = new RoomFactory();
        var session = new Session
        {
            ReportGate = new(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null, roomFactory: factory);
        model.Begin(session);
        await model.ApplyAsync(RoomGrant());
        factory.Room.Report = new(1, 2, true, "room", "assistant", "microphone");

        using var cancellation = new CancellationTokenSource();
        var reporting = model.ReportFinalPlaybackAsync(cancellation.Token);
        model.StopAudio();

        Assert.True(factory.Room.Disposed);
        Assert.NotNull(session.RtcReport);
        Assert.Equal(cancellation.Token, session.ReportToken);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reporting);

        Assert.Equal(2, session.RtcReport.PlaybackSeconds);
        Assert.Equal(0, session.Closes);
    }

    [Fact]
    public async Task DelayedPeriodicFailureDispatchAfterLocalEndCannotCloseOrReport()
    {
        using var audio = new Audio();
        var dispatcher = new DelayedDispatcher();
        var current = new Session
        {
            ReportGate = new(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(current);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAAA" }));
        await current.ReportEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        dispatcher.DelayNext = true;
        current.ReportGate.SetException(new IOException("Late playback failed"));
        await dispatcher.Queued.Task.WaitAsync(TimeSpan.FromSeconds(2));
        model.StopAudio();
        dispatcher.Release();
        await Task.Delay(100);

        Assert.Equal(0, current.Closes);
        Assert.Empty(model.Error);
        Assert.False(model.Ready);
    }

    private sealed class DelayedDispatcher : IDispatcherService
    {
        public bool DelayNext;
        public readonly TaskCompletionSource Queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action? pending;

        public Task RunOnUIThreadAsync(Action action)
        {
            if (!DelayNext)
            {
                action();

                return Task.CompletedTask;
            }

            DelayNext = false;
            pending = action;
            Queued.TrySetResult();

            return completed.Task;
        }

        public void Release()
        {
            pending!();
            completed.TrySetResult();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PeriodicReportFailureClosesOnlyAnActiveCall(bool stopLocally)
    {
        using var audio = new Audio();
        var current = new Session
        {
            ReportGate = new(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(current);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAAA" }));
        await current.ReportEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        if (stopLocally)
            model.StopAudio();

        current.ReportGate.SetException(new IOException("Playback failed"));
        await current.ReportFinished.Task.WaitAsync(TimeSpan.FromSeconds(2));

        if (!stopLocally)
            await current.CloseObserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
        else
            await Task.Delay(100); // Allow the owned periodic failure continuation to settle.

        Assert.Equal(stopLocally ? 0 : 1, current.Closes);
        Assert.Equal(stopLocally ? "" : "Playback failed", model.Error);
        Assert.False(model.Ready);
    }

    [Fact]
    public async Task ReplacingCallCancelsPeriodicPlaybackReportWithoutFailingReplacement()
    {
        using var audio = new Audio();
        var old = new Session
        {
            ReportGate = new(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(old);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAAA" }));

        try
        {
            await old.ReportEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

            var replacement = new Session();
            model.Begin(replacement);
            await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
            await old.ReportFinished.Task.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.True(old.ReportToken.IsCancellationRequested);
            Assert.True(model.Ready);
            Assert.Empty(model.Error);
            Assert.Equal(0, old.Closes);
            Assert.Equal(0, replacement.Closes);
        }
        finally
        {
            old.ReportGate.TrySetResult();
        }
    }

    [Fact]
    public async Task OutputMuteAccountsForAlreadyDeliveredAudioWithoutCancellingTasks()
    {
        using var audio = new Audio();
        var session = new Session();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(session);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", sessionId = "s", recording = new { allowed = false } }));
        await model.OutputCommand.ExecuteAsync(null);
        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 4, audio = "AQIDBA==" }));
        await model.ReportFinalPlaybackAsync();

        Assert.Equal(1, audio.Clears);
        Assert.Equal(0, audio.Played);
        Assert.Equal(2, session.Report?.DiscardedSamples);
        model.StopAudio();

        Assert.False(model.Ready);
    }

    [Fact]
    public async Task CurrentRoomDisconnectRecoversAndAcceptsTheNextGrant()
    {
        using var audio = new Audio();
        using var factory = new RoomFactory();
        var session = new RecoveringSession();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null, roomFactory: factory);
        model.Begin(session);
        await model.ApplyAsync(RoomGrant());
        await model.ApplyAsync(Event(new { type = "voice.session.media.state", mediaGeneration = 1, state = "disconnected" }));

        Assert.Equal(1, session.Recoveries);
        Assert.Equal("Reconnecting", model.Status);
        Assert.True(factory.Room.Disposed);

        factory.Room = new Room();
        await model.ApplyAsync(RoomGrant(2));
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        await model.ApplyAsync(Event(new { type = "voice.session.media.state", mediaGeneration = 2, state = "connected" }));

        Assert.True(model.Ready);
        Assert.True(factory.Room.Active);
        Assert.Equal(0, session.Closes);
    }

    [Fact]
    public async Task RecoveryQueuedBeforeHangupCannotReopenCallControls()
    {
        using var audio = new Audio();
        var dispatcher = new DelayedDispatcher();
        var session = new RecoveringSession();
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(session);
        dispatcher.DelayNext = true;
        session.Recover();
        await dispatcher.Queued.Task.WaitAsync(TimeSpan.FromSeconds(2));
        model.StopAudio();
        dispatcher.Release();

        Assert.Equal("Disconnected", model.Status);
        Assert.False(model.ShowCallControls);
    }

    [Fact]
    public async Task EndDuringQueuedRoomSetupDoesNotConnectDisposedAudio()
    {
        using var audio = new Audio();
        using var factory = new RoomFactory();
        var dispatcher = new DelayedDispatcher();
        using var model = new LiveCallViewModel(dispatcher, audio, null, roomFactory: factory);
        model.Begin(new Session());
        dispatcher.DelayNext = true;
        var setup = model.ApplyAsync(RoomGrant());
        await dispatcher.Queued.Task.WaitAsync(TimeSpan.FromSeconds(2));
        model.StopAudio();
        dispatcher.Release();
        await setup.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, factory.Room.Connections);
        Assert.Equal("Disconnected", model.Status);
    }

    [Theory]
    [InlineData("connected", false)]
    [InlineData("disconnected", false)]
    [InlineData("connected", true)]
    [InlineData("disconnected", true)]
    public async Task QueuedRoomStateCannotRestartOrCloseAnotherCall(string state, bool replace)
    {
        using var audio = new Audio();
        using var factory = new RoomFactory();
        var dispatcher = new DelayedDispatcher();
        var first = new Session();
        var replacement = new Session();
        using var model = new LiveCallViewModel(dispatcher, audio, null, roomFactory: factory);
        model.Begin(first);
        await model.ApplyAsync(RoomGrant());
        dispatcher.DelayNext = true;
        var pending = model.ApplyAsync(Event(new { type = "voice.session.media.state", mediaGeneration = 1, state }));
        await dispatcher.Queued.Task.WaitAsync(TimeSpan.FromSeconds(2));
        model.StopAudio();

        if (replace)
            model.Begin(replacement);

        dispatcher.Release();
        await pending.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(0, first.Closes);
        Assert.Equal(0, replacement.Closes);
        Assert.Equal(replace ? "Connecting" : "Disconnected", model.Status);
        Assert.Empty(model.Error);
    }

    private static JsonElement RoomGrant(int mediaGeneration = 1) => Event(new
    {
        type = "voice.session.media",
        grant = new
        {
            transport = "webrtc", mediaGeneration, room = "room", url = "wss://rtc.example",
            token = "fixture", identity = "client", assistantIdentity = "worker",
            assistantTrack = "assistant", microphoneTrack = "microphone"
        }
    });

    [Fact]
    public async Task RtcReadinessRequiresLocalWorkerAndProviderAndEndDisposesAudio()
    {
        using var audio = new Audio();
        using var factory = new RoomFactory();
        var session = new Session();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null, roomFactory: factory);
        model.Begin(session);
        await model.ApplyAsync(RoomGrant());

        Assert.Equal(1, session.MediaReady);
        Assert.True(model.UsesRtc);
        Assert.False(model.Ready);
        Assert.False(factory.Room.Active);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = true } }));

        Assert.False(model.Ready);
        await model.ApplyAsync(Event(new { type = "voice.session.media.state", mediaGeneration = 2, state = "connected" }));

        Assert.False(model.Ready);
        await model.ApplyAsync(Event(new { type = "voice.session.media.state", mediaGeneration = 1, state = "connected" }));

        Assert.True(model.Ready);
        Assert.True(factory.Room.Active);
        Assert.Equal(0, audio.Starts);
        factory.Room.Connection(false);

        Assert.False(model.Ready);
        Assert.False(factory.Room.Active);
        factory.Room.Connection(true);

        Assert.True(model.Ready);
        await model.MicrophoneCommand.ExecuteAsync(null);

        Assert.True(factory.Room.Muted);
        model.StopAudio();

        Assert.True(factory.Room.Disposed);
        Assert.False(model.Ready);
        factory.Room.Connection(true);

        Assert.False(model.Ready);
        Assert.Equal("Disconnected", model.Status);
    }

    [Fact]
    public async Task WebSocketRecoveryClearsThePriorConnectionNotice()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.error", message = "Media disconnected", fatal = false }));

        Assert.Equal("Media disconnected", model.Error);
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        Assert.True(model.Ready);
        Assert.Empty(model.Error);
    }

    [Fact]
    public async Task RtcRecoveryKeepsTheNoticeUntilAllReadinessChecksPass()
    {
        using var audio = new Audio();
        using var factory = new RoomFactory();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null, roomFactory: factory);
        model.Begin(new Session());
        await model.ApplyAsync(RoomGrant());
        await model.ApplyAsync(Event(new { type = "voice.error", message = "Media disconnected", fatal = false }));
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        Assert.False(model.Ready);
        Assert.Equal("Media disconnected", model.Error);
        await model.ApplyAsync(Event(new { type = "voice.session.media.state", mediaGeneration = 2, state = "connected" }));

        Assert.False(model.Ready);
        Assert.Equal("Media disconnected", model.Error);
        await model.ApplyAsync(Event(new { type = "voice.session.media.state", mediaGeneration = 1, state = "connected" }));

        Assert.True(model.Ready);
        Assert.Empty(model.Error);
    }

    [Fact]
    public async Task RecoveryDoesNotClearANewerUnrelatedFailure()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.error", message = "Media disconnected", fatal = false }));
        model.ReportFailure("Input acknowledgment is uncertain");
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        Assert.Equal("Input acknowledgment is uncertain", model.Error);
    }

    private sealed class RoomFactory : IVoiceRoomAudioFactory, IDisposable
    {
        public Room Room = new();

        public IVoiceRoomAudio Create() => Room;

        public void Dispose() => Room.Dispose();
    }

    private sealed class Room : IVoiceRoomAudio
    {
        public event Action<bool>? ConnectionChanged;

        public event Action<Exception>? Failed
        {
            add
            {
            }

            remove
            {
            }
        }

        public bool Active, Muted, Disposed;
        public int Connections;
        public VoiceRtcPlaybackReport? Report;

        public VoiceRtcPlaybackReport? Playback => Disposed ? null : Report;

        public Task ConnectAsync(VoiceMediaGrantDto grant, CancellationToken token)
        {
            Connections++;
            Connection(true);

            return Task.CompletedTask;
        }

        public void Connection(bool ready) => ConnectionChanged?.Invoke(ready);

        public void SetControls(bool active, bool microphoneMuted, bool outputMuted)
        {
            Active = active;
            Muted = microphoneMuted;
        }

        public void Dispose()
        {
            Disposed = true;
            Active = false;
        }
    }

    [Fact]
    public async Task SavedTypedInputKeepsItsRowAndActualMessageIdentity()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        var messages = new List<ChatMessageDto>();
        model.MessageUpdated += (message, _, _) => messages.Add(message);

        var typed = Event(new { type = "message.persisted", role = "user", provenance = "typed", messageId = "typed-message", content = new object[] { new { type = "text", text = "I approve" }, new { type = "image", mediaId = "image" }, new { type = "image", mediaId = "image" } } });
        model.Input.Text = "Unsent draft";
        await model.ApplyAsync(typed);

        var row = Assert.Single(model.Captions);
        await model.ApplyAsync(Event(new { type = "conversation.entry.added", entry = new { id = "spoken", speaker = "assistant", revision = 1, text = "Approved" } }));
        await model.ApplyAsync(typed);

        Assert.Same(row, model.Captions[0]);
        Assert.Equal(2, model.Captions.Count);
        Assert.Equal("user", row.Speaker);
        Assert.Contains("I approve", row.Text);
        Assert.Contains("1 image attached", row.Text);

        var saved = Assert.Single(messages);

        Assert.Equal("typed-message", saved.Id);
        Assert.Equal("conversation", saved.ConversationId);
        Assert.Collection(saved.Content,
            item => Assert.Equal("I approve", item.Text),
            item => Assert.Equal("image", item.MediaId),
            item => Assert.Equal("image", item.MediaId));
        Assert.Null(saved.Realtime);
        Assert.Null(saved.Voice);
        Assert.Equal("Unsent draft", model.Input.Text);
        Assert.Equal(0, audio.Clears);
    }

    [Fact]
    public async Task MalformedTypedContentDoesNotReserveTheMessageIdOrDiscardValidItems()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        var messages = new List<ChatMessageDto>();
        model.MessageUpdated += (message, _, _) => messages.Add(message);

        static JsonElement Typed(object content) => Event(new
        {
            type = "message.persisted",
            role = "user",
            provenance = "typed",
            messageId = "retry",
            content
        });

        await model.ApplyAsync(Typed("invalid"));
        await model.ApplyAsync(Typed(new object[] { 1, new { type = "text", text = " " }, new { type = "image", mediaId = 42 } }));

        Assert.Empty(model.Captions);
        Assert.Empty(messages);

        var valid = Typed(new object?[]
        {
            new { type = "text", text = "First" },
            null,
            new { type = "text", text = false },
            new { type = "image", mediaId = "photo" },
            new { type = "text", text = "Last" }
        });
        await model.ApplyAsync(valid);
        await model.ApplyAsync(valid);

        Assert.Equal("First\nLast\n1 image attached", Assert.Single(model.Captions).Text);
        var saved = Assert.Single(messages);
        Assert.Equal("retry", saved.Id);
        Assert.Collection(saved.Content,
            item => Assert.Equal("First", item.Text),
            item => Assert.Equal("photo", item.MediaId),
            item => Assert.Equal("Last", item.Text));
    }

    [Fact]
    public async Task TypedImageOnlyInputDoesNotInventSpeechOrAcceptAnotherSession()
    {
        using var audio = new Audio();
        using var model = new LiveCallViewModel(new Dispatcher(), audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        var image = new
        {
            type = "message.persisted",
            role = "user",
            provenance = "typed",
            messageId = "images",
            content = new[]
            {
                new
                {
                    type = "image",
                    mediaId = "one"
                },
                new
                {
                    type = "image",
                    mediaId = "two"
                }
            }
        };
        var foreign = JsonSerializer.SerializeToElement(new { type = "message.persisted", sessionId = "other", conversationId = "conversation", payload = image });
        await model.ApplyAsync(foreign);

        Assert.Empty(model.Captions);
        await model.ApplyAsync(Event(new { type = "message.persisted", role = "assistant", provenance = "typed", messageId = "ignored", content = new[] { new { type = "text", text = "Assistant" } } }));

        Assert.Empty(model.Captions);
        await model.ApplyAsync(Event(image));

        Assert.Equal("2 images attached", Assert.Single(model.Captions).Text);
        await model.ApplyAsync(Event(new { type = "voice.command.accepted", commandId = "input" }));

        Assert.Single(model.Captions);
    }

    [Fact]
    public async Task DelayedTimelineRenderingDoesNotBlockAudioIngestion()
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher();
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        dispatcher.Hold = true;
        await model.ApplyAsync(Event(new { type = "conversation.entry.added", entry = new { id = "caption", speaker = "assistant", revision = 1, text = "First" } }));
        await model.ApplyAsync(Event(new { type = "conversation.entry.updated", entry = new { id = "caption", speaker = "assistant", revision = 2, text = "Final" } }));
        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAA=" }));

        Assert.Empty(model.Captions);
        Assert.Equal(1, audio.Played);
        dispatcher.Drain();

        Assert.Equal("Final", Assert.Single(model.Captions).Text);
    }

    [Fact]
    public async Task DeferredOldTimelineCannotMutateAReplacementCall()
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher
        {
            Hold = true
        };
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "conversation.entry.added", entry = new { id = "old", speaker = "assistant", revision = 1, text = "Stale" } }));
        model.Begin(new Session());
        dispatcher.Drain();

        Assert.Empty(model.Captions);
    }

    [Fact]
    public async Task DeferredTimelineOverloadFailsWithoutDiscardingQueuedUpdates()
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher
        {
            Hold = true
        };
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(new Session());

        for (var revision = 1; revision <= 64; revision++)
            await model.ApplyAsync(Event(new { type = "conversation.entry.updated", entry = new { id = "caption", speaker = "assistant", revision, text = revision.ToString(System.Globalization.CultureInfo.InvariantCulture) } }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyAsync(Event(new { type = "conversation.entry.updated", entry = new { id = "caption", speaker = "assistant", revision = 65, text = "Overflow" } })));
        dispatcher.Drain();

        Assert.Equal("64", Assert.Single(model.Captions).Text);
    }

    [Theory]
    [InlineData("voice.session.usage")]
    [InlineData("voice.session.state")]
    [InlineData("voice.command.accepted")]
    public async Task UndisplayedControlEventsNeverWaitForUi(string type)
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher();
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));
        dispatcher.Hold = true;

        var applying = model.ApplyAsync(Event(new { type }));

        Assert.True(applying.IsCompletedSuccessfully);
        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAA=" }));

        Assert.Equal(1, audio.Played);
        dispatcher.Drain();
    }

    [Fact]
    public async Task PassiveTaskAndRecordingPresentationNeverBlocksAudioAndKeepsOrder()
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher();
        using var model = new LiveCallViewModel(dispatcher, audio, new HistoryData());
        model.Begin(new Session());
        await model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = true } }));
        dispatcher.Hold = true;

        foreach (var value in new object[]
        {
            new
            {
                type = "voice.task.associated",
                runId = "run"
            },
            new
            {
                type = "voice.recording.updated",
                fullCallActive = true,
                status = "active"
            },
            new
            {
                type = "voice.recording.updated",
                fullCallActive = false,
                status = "finalizing"
            }
        }

        )
            Assert.True(model.ApplyAsync(Event(value)).IsCompletedSuccessfully);

        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAA=" }));

        Assert.Equal(1, audio.Played);
        Assert.Empty(model.Tasks);
        dispatcher.Drain();

        Assert.Equal("run", Assert.Single(model.Tasks).RunId);
        Assert.Equal("finalizing", model.RecordingStatus);
        Assert.Equal("Record full call", model.RecordingLabel);
    }

    [Fact]
    public async Task PassiveUpdatesFromOldCallCannotMutateReplacement()
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher
        {
            Hold = true
        };
        using var model = new LiveCallViewModel(dispatcher, audio, new HistoryData());
        model.Begin(new Session());

        Assert.True(model.ApplyAsync(Event(new { type = "voice.task.associated", runId = "old" })).IsCompletedSuccessfully);
        Assert.True(model.ApplyAsync(Event(new { type = "voice.recording.updated", fullCallActive = true, status = "active" })).IsCompletedSuccessfully);
        model.Begin(new Session());
        dispatcher.Drain();

        Assert.Empty(model.Tasks);
        Assert.Equal("Off", model.RecordingStatus);
    }

    [Fact]
    public async Task ReadinessStillSettlesBeforeAudioCanPlay()
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher
        {
            Hold = true
        };
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(new Session());

        var ready = model.ApplyAsync(Event(new { type = "voice.session.ready", recording = new { allowed = false } }));

        Assert.False(ready.IsCompleted);
        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 1, audio = "AAA=" }));

        Assert.Equal(0, audio.Played);
        dispatcher.Drain();
        await ready;
        await model.ApplyAsync(Event(new { type = "voice.audio.delta", audioSequence = 2, audio = "AAA=" }));

        Assert.Equal(1, audio.Played);
    }

    [Fact]
    public async Task PassiveUpdatesShareTheExistingBoundWithCaptions()
    {
        using var audio = new Audio();
        var dispatcher = new DeferredDispatcher
        {
            Hold = true
        };
        using var model = new LiveCallViewModel(dispatcher, audio, null);
        model.Begin(new Session());

        for (var revision = 1; revision <= 63; revision++)
            await model.ApplyAsync(Event(new { type = "conversation.entry.updated", entry = new { id = "caption", speaker = "assistant", revision, text = revision.ToString(System.Globalization.CultureInfo.InvariantCulture) } }));

        await model.ApplyAsync(Event(new { type = "voice.recording.updated", status = "available" }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyAsync(Event(new { type = "voice.recording.updated", status = "overflow" })));
        dispatcher.Drain();

        Assert.Equal("63", Assert.Single(model.Captions).Text);
        Assert.Equal("available", model.RecordingStatus);
    }

    private sealed class DeferredDispatcher : IDispatcherService
    {
        public bool Hold;
        private readonly Queue<(Action Action, TaskCompletionSource Completion)> actions = new();

        public Task RunOnUIThreadAsync(Action action)
        {
            if (!Hold)
            {
                action();

                return Task.CompletedTask;
            }

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            actions.Enqueue((action, completion));

            return completion.Task;
        }

        public void Drain()
        {
            Hold = false;

            while (actions.TryDequeue(out var queued))
            {
                try
                {
                    queued.Action();
                    queued.Completion.SetResult();
                }
                catch (Exception error)
                {
                    queued.Completion.SetException(error);
                }
            }
        }
    }

    private static JsonElement Event(object value)
    {
        var payload = JsonSerializer.SerializeToElement(value);

        return JsonSerializer.SerializeToElement(new { version = 1, type = payload.GetProperty("type").GetString(), sessionId = "s", conversationId = "conversation", epoch = 1, generation = 1, sequence = 1, payload });
    }

    private sealed class Dispatcher : IDispatcherService
    {
        public Task RunOnUIThreadAsync(Action action)
        {
            action();

            return Task.CompletedTask;
        }
    }

    private sealed class Audio : IAudioSessionService
    {
        public event Action<byte[]>? AudioChunkCaptured
        {
            add
            {
            }

            remove
            {
            }
        }

        public bool Muted;
        public int Clears;
        public int Played;
        public int Starts;
        public int Stops;

        public event Action<Exception>? AudioFailed;

        public void Fail(Exception error) => AudioFailed?.Invoke(error);

        public Task StartRecordingAsync()
        {
            Starts++;

            return Task.CompletedTask;
        }

        public void StopRecording()
        {
            Stops++;
        }

        public void ClearPlayer() => Clears++;

        public Task PlayAudioFromBase64(string base64Data)
        {
            Played++;

            return Task.CompletedTask;
        }

        public Task WaitForPlaybackCompletionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void SetMicrophoneMuted(bool muted) => Muted = muted;

        public void Dispose()
        {
        }
    }

    private sealed class RecoveringSession : Session, IRecoveringLiveVoiceSession
    {
        public event Action? Recovering;
        public void Recover() => Recovering?.Invoke();

        public int Recoveries { get; private set; }

        public Task RecoverMediaAsync()
        {
            Recoveries++;
            Recover();

            return Task.CompletedTask;
        }
    }

    private class Session : ILiveVoiceSession
    {
        public List<byte[]> CameraFrames { get; } = [];

        public List<byte[]> CameraVideo { get; } = [];

        public Task SendVideoAccessUnitAsync(ReadOnlyMemory<byte> h264, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CameraVideo.Add(h264.ToArray());
            return Task.CompletedTask;
        }

        public Task SendVideoFrameAsync(ReadOnlyMemory<byte> jpeg, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CameraFrames.Add(jpeg.ToArray());
            return Task.CompletedTask;
        }

        public bool IsOpen => true;

        public string? SessionId => "s";

        public TaskCompletionSource? Mute;
        public bool RecordingRequested;
        public CancellationToken RecordingToken;
        public int Closes;
        public Exception? CloseError;

        public TaskCompletionSource CloseObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int MediaReady;
        public VoiceRtcPlaybackReport? RtcReport;

        public async Task ReportRtcPlaybackAsync(VoiceRtcPlaybackReport report, CancellationToken cancellationToken = default)
        {
            RtcReport = report;
            ReportToken = cancellationToken;

            if (ReportGate != null)
                await ReportGate.Task.WaitAsync(cancellationToken);
        }

        public Task MediaReadyAsync(int generation, CancellationToken cancellationToken = default)
        {
            MediaReady = generation;

            return Task.CompletedTask;
        }

        public VoicePlaybackReport? Report;
        public TaskCompletionSource? ReportGate;
        public readonly TaskCompletionSource ReportEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource ReportFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ReportToken;

        public Task SetMicrophoneMutedAsync(bool muted, CancellationToken cancellationToken = default) => Mute?.Task ?? Task.CompletedTask;

        public Task SetOutputMutedAsync(bool muted, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SetRecordingAsync(bool enabled, CancellationToken cancellationToken = default)
        {
            RecordingRequested = enabled;
            RecordingToken = cancellationToken;

            return Task.CompletedTask;
        }

        public async Task ReportPlaybackAsync(VoicePlaybackReport report, CancellationToken cancellationToken = default)
        {
            Report = report;
            ReportToken = cancellationToken;
            ReportEntered.TrySetResult();

            try
            {
                if (ReportGate != null)
                    await ReportGate.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                ReportFinished.TrySetResult();
            }
        }

        public Task ConfigureAsync(RealtimeVoiceConfigureOptions options, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SendAudioAsync(byte[] audio, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<RealtimeVoiceSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task CloseAsync(string reason, CancellationToken cancellationToken = default)
        {
            Closes++;
            CloseObserved.TrySetResult();

            return CloseError == null ? Task.CompletedTask : Task.FromException(CloseError);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class HistoryData : IVoiceSessionDataService
    {
        public string ConversationId = "conversation";
        public string SessionStatus = "active";
        public string RecordingStatus = "available";
        public string TaskStatus = "awaiting_approval";
        public int RecordingReads;
        public readonly TaskCompletionSource ThirdRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource SuccessfulRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Exception? ReadFailure;
        public string Played = "";
        public int Decisions;
        public string[] TaskIds = ["run"];
        public string? FailedTask;
        public Action? BeforeTaskRead;
        public List<string> TaskReads = [];
        public TaskCompletionSource? Wait;

        public async Task<JsonElement?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            if (Wait != null)
                await Wait.Task; // An adapter may complete late despite cancellation.

            return JsonSerializer.SerializeToElement(new { session = new { sessionId, conversationId = ConversationId, status = SessionStatus }, tasks = TaskIds.Select(runId => new { runId }), entries = new[] { new { id = "caption", speaker = "assistant", revision = 1, text = "Spoken earlier" } }, });
        }

        public Task<VoiceRecordingsDto> GetRecordingsAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref RecordingReads) == 3) ThirdRead.TrySetResult();
            if (ReadFailure != null) return Task.FromException<VoiceRecordingsDto>(ReadFailure);
            SuccessfulRead.TrySetResult();
            return Task.FromResult(new VoiceRecordingsDto { Status = RecordingStatus, Recordings = [new() { Id = "recording", SessionId = sessionId, MediaId = "media", Kind = "assistant", Status = RecordingStatus }], });
        }

        public Task PlayRecordingAsync(string sessionId, string recordingId, CancellationToken cancellationToken = default)
        {
            Played = $"{sessionId}:{recordingId}";

            return Task.CompletedTask;
        }

        public void StopReplay()
        {
        }

        public Task PlayRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default)
        {
            Played = $"{sessionId}:{kind}";

            return Task.CompletedTask;
        }

        public Task ExportRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<RunRecoveryResponseDto> GetTaskAsync(string runId, CancellationToken cancellationToken = default)
        {
            BeforeTaskRead?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            TaskReads.Add(runId);
            return runId == FailedTask ? Task.FromException<RunRecoveryResponseDto>(new HttpRequestException("Parent unavailable"))
                : Task.FromResult(new RunRecoveryResponseDto { RunId = runId, ConversationId = ConversationId, Status = TaskStatus, LatestSequence = 2 });
        }

        public Task<RunResultResponseDto> GetTaskResultAsync(string runId, CancellationToken cancellationToken = default) => Task.FromResult(new RunResultResponseDto { RunId = runId });

        public Task DecideApprovalAsync(
            string runId,
            string approvalId,
            bool approved,
            CancellationToken cancellationToken = default)
        {
            Decisions++;

            return Task.CompletedTask;
        }

        public Task CancelTaskAsync(string runId, CancellationToken cancellationToken = default) => throw new InvalidOperationException("History cleanup must not cancel tasks.");

        public string? GetPendingApprovalDecision(string runId) => null;

        public bool TryMarkApprovalDecision(string runId, string approvalId) => true;

        public void ClearApprovalDecision(string runId, string approvalId)
        {
        }
    }
}
