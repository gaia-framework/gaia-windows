using System.Reflection;
using System.Text.Json;
using GaiaDesktop.Services.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceCaptureSendOwnershipTests
{
    private static readonly string[] FinalReportOrder = ["report", "close"];

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        public readonly object Page;
        public readonly Type PageType;
        public readonly List<string> Diagnostics = [];
        public readonly List<string> Notifications = [];
        public readonly List<CancellationTokenSource> Lifetimes = [];
        public readonly TaskCompletionSource DispatcherQueued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action? queued;
        private TaskCompletionSource? queuedCompletion;
        public bool DelayNextDispatch;
        public bool DelayWhenConnectable;
        public bool RejectText;
        public bool CancelSend;
        public bool ThrowOldDispose;
        public bool BlockReport;
        public Exception? ReceiveTermination { get; set; }
        public readonly TaskCompletionSource ReportEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource ReleaseReport = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ReportToken, CloseToken;
        public readonly List<string> Order = [];
        public readonly VoiceCallCoordinator Coordinator = new();
        public int AudioStops, AudioStarts;
        public Action<Exception>? CaptureFailure { get; private set; }
        public Func<Task> StartCapture { get; set; } = () => Task.CompletedTask;
        public int RealtimeClears, RealtimeFragments, Replays;
        public readonly TaskCompletionSource Waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<string> Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<string> Completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int OldCloses, NewCloses, OldDisposes, NewDisposes;

        public LiveCallViewModel Live => (LiveCallViewModel)PageType.GetProperty("LiveCall")!.GetValue(Page)!;

        public IRealtimeVoiceSession? Current => (IRealtimeVoiceSession?)PageType.GetField(SessionField, Flags)!.GetValue(Page);

        private string SessionField => PageType == typeof(VoiceChatViewModel) ? "_realtimeSession" : "_realtimeVoiceSession";

        private string LifetimeField => PageType == typeof(VoiceChatViewModel) ? "_cts" : "_realtimeVoiceCts";

        private CancellationTokenSource? currentLifetime;

        public Fixture(bool dedicated)
        {
            PageType = dedicated ? typeof(VoiceChatViewModel) : typeof(ChatPageViewModel);
            var constructor = PageType.GetConstructors().Single();
            Page = constructor.Invoke(constructor.GetParameters().Select(ResolveDependency).ToArray());
        }

        private object? ResolveDependency(ParameterInfo parameter)
        {
            if (parameter.Name == "callCoordinator")
                return Coordinator;
            if (!parameter.ParameterType.IsInterface || (parameter.IsOptional && parameter.Name != "loggerService"))
                return null;

            var proxy = DispatchProxy.Create(parameter.ParameterType, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = HandleDependencyCall;
            return proxy;
        }

        private object? HandleDependencyCall(MethodInfo method, object?[]? args)
        {
            switch (method.Name)
            {
                case "RunOnUIThreadAsync":
                    return Dispatch((Action)args![0]!);
                case "Warn":
                    Diagnostics.Add((string)args![0]!);
                    break;
                case "Display":
                    Notifications.Add((string)args![0]!);
                    break;
                case "StopRecording":
                    AudioStops++;
                    break;
                case "StartRecordingAsync":
                    AudioStarts++;
                    CaptureFailure = args is [Action<Exception> failed] ? failed : null;
                    return StartCapture();
                case "ClearPlayer":
                    RealtimeClears++;
                    break;
                case "PlayAudioFromBase64":
                    RealtimeFragments++;
                    break;
                case "WaitForPlaybackCompletionAsync":
                    Waiting.TrySetResult();
                    return Drained.Task;
            }

            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        }

        private Task Dispatch(Action action)
        {
            if (DelayNextDispatch || (DelayWhenConnectable && Page is VoiceChatViewModel { CanConnect: true }))
            {
                DelayNextDispatch = false;
                DelayWhenConnectable = false;
                queued = action;
                queuedCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                DispatcherQueued.TrySetResult();

                return queuedCompletion.Task;
            }

            action();
            return Task.CompletedTask;
        }

        public ILiveVoiceSession Session(bool replacement, bool failReceive = false)
        {
            var proxy = DispatchProxy.Create<ILiveVoiceSession, ChatImageDraftSettingsTests.InterfaceStub>();
            ((ChatImageDraftSettingsTests.InterfaceStub)(object)proxy).Handler =
                (method, args) => HandleLiveCall(method, args, replacement, failReceive);

            return proxy;
        }

        private object? HandleLiveCall(MethodInfo method, object?[]? args, bool replacement, bool failReceive)
        {
            switch (method.Name)
            {
                case "get_IsOpen":
                    return true;
                case "ReceiveAsync" when ReceiveTermination is { } termination:
                    return Task.FromException<RealtimeVoiceSessionMessage>(termination);
                case "ReceiveAsync" when failReceive:
                    return Task.FromException<RealtimeVoiceSessionMessage>(new IOException("Receive failed"));
                case "SendTextAsync" when RejectText:
                    return Task.FromException(new IOException("Old send rejected"));
                case "SendAudioAsync":
                    return FailAudioSend();
                case "ReportPlaybackAsync":
                    ReportToken = (CancellationToken)args![1]!;
                    Order.Add("report");
                    ReportEntered.TrySetResult();
                    return BlockReport ? ReleaseReport.Task.WaitAsync(ReportToken) : Task.CompletedTask;
                case "CloseAsync":
                    Order.Add("close");
                    CloseToken = (CancellationToken)args![1]!;
                    if (replacement)
                        NewCloses++;
                    else
                        OldCloses++;
                    return Task.CompletedTask;
                case "DisposeAsync":
                    if (replacement)
                        NewDisposes++;
                    else
                        OldDisposes++;
                    return !replacement && ThrowOldDispose ? new ValueTask(Task.FromException(new IOException("PRIVATE_DISPOSAL_DETAIL"))) : ValueTask.CompletedTask;
                default:
                    return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            }
        }

        private Task FailAudioSend()
        {
            if (!CancelSend)
                return Task.FromException(new IOException("PRIVATE_PROVIDER_DETAIL"));

            currentLifetime!.Cancel();
            return Task.FromException(new OperationCanceledException(currentLifetime.Token));
        }

        public IRealtimeVoiceSession LegacySession(Task? closing = null)
        {
            var proxy = DispatchProxy.Create<IRealtimeVoiceSession, ChatImageDraftSettingsTests.InterfaceStub>();
            ((ChatImageDraftSettingsTests.InterfaceStub)(object)proxy).Handler = (method, args) =>
            {
                if (method.Name == "get_IsOpen")
                    return true;
                if (method.Name == "SendPlaybackCompletedAsync")
                    Completed.TrySetResult((string)args![0]!);
                if (method.Name == "SendPlaybackCancelledAsync")
                    Cancelled.TrySetResult((string)args![0]!);
                if (method.Name is "SendTextAsync" or "SendToolApprovalDecisionAsync")
                    Replays++;

                if (method.Name == "CloseAsync")
                {
                    OldCloses++;
                    CloseToken = (CancellationToken)args![1]!;

                    return closing ?? Task.CompletedTask;
                }

                if (method.Name == "DisposeAsync")
                {
                    OldDisposes++;

                    return ValueTask.CompletedTask;
                }

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };

            return proxy;
        }

        public async Task InstallAsync(IRealtimeVoiceSession session)
        {
            currentLifetime = new();
            Lifetimes.Add(currentLifetime);
            PageType.GetField(SessionField, Flags)!.SetValue(Page, session);
            PageType.GetField(LifetimeField, Flags)!.SetValue(Page, currentLifetime);
            PageType.GetField(PageType == typeof(VoiceChatViewModel) ? "_ending" : "voiceEnding", Flags)!.SetValue(Page, false);
            await Coordinator.AcquireAsync(Page, () => CloseAsync(), currentLifetime.Token);
            Live.Begin(session as ILiveVoiceSession);
            await Live.ApplyAsync(JsonSerializer.SerializeToElement(new { type = "voice.session.ready", sessionId = "s", conversationId = "c", payload = new { recording = new { allowed = false } } }));

            if (PageType == typeof(ChatPageViewModel))
                PageType.GetField("_realtimeCallStatus", Flags)!.SetValue(Page, "Ready");
        }

        public void EnableFinalReport() => typeof(LiveCallViewModel).GetField("receivedSequence", Flags)!.SetValue(Live, 1L);

        public Task SendAsync() => (Task)PageType.GetMethod(PageType == typeof(VoiceChatViewModel) ? "SendCapturedAudioAsync" : "SendCapturedRealtimeAudioAsync", Flags)!.Invoke(Page, [new byte[1920]])!;

        public Task ReceiveChatAsync(IRealtimeVoiceSession session) =>
            (Task)PageType.GetMethod("ReceiveRealtimeVoiceLoopAsync", Flags)!.Invoke(Page, [session, Lifetimes.Single().Token])!;

        public Task ReceiveAsync(string message)
        {
            var dedicated = Page is VoiceChatViewModel;
            var name = dedicated ? "HandleTextMessageAsync" : "HandleRealtimeVoiceTextMessageAsync";
            var handler = PageType.GetMethod(name, Flags)!;

            return (Task)handler.Invoke(Page, dedicated ? [message] : [message, Current])!;
        }

        public Task CloseAsync(IRealtimeVoiceSession? expected = null)
        {
            var dedicated = PageType == typeof(VoiceChatViewModel);
            var close = PageType.GetMethod(dedicated ? "CloseAsync" : "CloseRealtimeVoiceSessionAsync", Flags)!;
            return (Task)close.Invoke(Page, dedicated ? ["User ended old call", expected, false] : ["User ended old call", expected])!;
        }

        public void ReleaseDispatcher()
        {
            var action = queued!;
            var completion = queuedCompletion!;
            queued = null;
            queuedCompletion = null;
            action();
            completion.SetResult();
        }

        public void Dispose()
        {
            if (Page is IDisposable disposable)
                disposable.Dispose();

            foreach (var lifetime in Lifetimes)
                lifetime.Dispose();

            Coordinator.Dispose();
        }
    }

    [Fact]
    public async Task DirectVoiceSendDoesNotReplaceAPendingSendCommand()
    {
        using var fixture = new Fixture(dedicated: true);
        await fixture.InstallAsync(fixture.LegacySession());
        var page = (VoiceChatViewModel)fixture.Page;
        page.ConnectionStatus = "Ready";
        page.MessageText = "first";

        // Hold the first send at the transcript update while the next draft is entered.
        fixture.DelayNextDispatch = true;
        var pending = page.SendMessageCommand.ExecuteAsync(null);
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await page.SendTextMessage("   ").WaitAsync(TimeSpan.FromSeconds(3));
        page.MessageText = "next draft";
        Assert.Same(pending, page.SendMessageCommand.ExecutionTask);
        Assert.True(page.SendMessageCommand.IsRunning);
        Assert.False(page.SendMessageCommand.CanExecute(null));

        fixture.ReleaseDispatcher();
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, fixture.Replays);
        Assert.Equal("next draft", page.MessageText);
        Assert.True(page.SendMessageCommand.CanExecute(null));
    }

    [Fact]
    public async Task VoicePageSendsOnceAndKeepsTheNextDraftAfterHangup()
    {
        using var fixture = new Fixture(dedicated: true);
        await fixture.InstallAsync(fixture.LegacySession());
        var page = (VoiceChatViewModel)fixture.Page;
        page.ConnectionStatus = "Ready";

        await page.SendTextMessage("  hello  ").WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains("Sent: hello", page.Messages);
        Assert.Empty(page.MessageText);

        await page.EndSession().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("Disconnected", page.ConnectionStatus);
        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(1, fixture.OldDisposes);

        await page.SendTextMessage("next draft").WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("next draft", page.MessageText);
        Assert.Equal(1, fixture.Replays);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedSendResultStaysWithItsOwnCall(bool reject)
    {
        using var fixture = new Fixture(dedicated: true) { RejectText = reject };
        await fixture.InstallAsync(fixture.Session(false));
        var page = (VoiceChatViewModel)fixture.Page;
        page.MessageText = "old message";
        fixture.DelayNextDispatch = true;
        var sending = page.SendMessageCommand.ExecuteAsync(null);
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));

        await page.EndSession().WaitAsync(TimeSpan.FromSeconds(3));
        await fixture.InstallAsync(fixture.Session(true));
        page.MessageText = "new draft";
        fixture.ReleaseDispatcher();
        await sending.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(fixture.Live.Ready);
        Assert.Equal("new draft", page.MessageText);
        Assert.DoesNotContain("Sent: old message", page.Messages);
        Assert.DoesNotContain("Error: Old send rejected", page.Messages);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReadyQueuedBeforeHangupCannotRestartCapture(bool dedicated, bool live)
    {
        using var fixture = new Fixture(dedicated);
        var session = live ? fixture.Session(false) : fixture.LegacySession();
        await fixture.InstallAsync(session);

        if (live)
            fixture.Live.Begin((ILiveVoiceSession)session);

        var message = live
            ? JsonSerializer.Serialize(new { type = "voice.session.ready", sessionId = "s", payload = new { recording = new { allowed = false } } })
            : JsonSerializer.Serialize(new { type = "realtime.configured" });
        if (!live && fixture.Page is VoiceChatViewModel voice)
        {
            // Let the received-message dispatch finish. Pause between Ready and microphone startup.
            voice.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(voice.IsSessionActive) && voice.ConnectionStatus == "Ready")
                    fixture.DelayNextDispatch = true;
            };
        }
        else
        {
            fixture.DelayNextDispatch = true;
        }

        var receive = fixture.ReceiveAsync(message);
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(receive.IsCompleted);
        await fixture.CloseAsync();
        fixture.ReleaseDispatcher();
        await receive.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(0, fixture.AudioStarts);
        Assert.False(fixture.Live.Ready);
        Assert.Equal("Disconnected", dedicated
            ? ((VoiceChatViewModel)fixture.Page).ConnectionStatus
            : ((ChatPageViewModel)fixture.Page).RealtimeCallStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealtimeInputFailureKeepsTextAvailableWithoutExposingDeviceDetails(bool synchronous)
    {
        using var fixture = new Fixture(dedicated: true);
        var session = fixture.LegacySession();
        await fixture.InstallAsync(session);
        var page = (VoiceChatViewModel)fixture.Page;
        var error = new InvalidOperationException("private device detail");
        fixture.StartCapture = () => synchronous ? throw error : Task.FromException(error);

        await fixture.ReceiveAsync(JsonSerializer.Serialize(new { type = "realtime.configured" }));

        Assert.Same(session, fixture.Current);
        Assert.Equal("Microphone unavailable", page.ConnectionStatus);
        Assert.Contains("microphone", page.SetupError);
        Assert.DoesNotContain(error.Message, page.SetupError);
        Assert.DoesNotContain("Listening", page.TranscriptPreview);
        Assert.DoesNotContain(page.Messages, value => value.Contains(error.Message) || value.Contains("invalid JSON"));
        Assert.DoesNotContain(fixture.Diagnostics, value => value.Contains(error.Message));

        await page.SendTextMessage("Still here");
        Assert.Equal(1, fixture.Replays);
        await fixture.ReceiveAsync(JsonSerializer.Serialize(new { type = "response.output_audio.delta", delta = "AQI=" }));
        Assert.Equal(1, fixture.RealtimeFragments);

        await page.EndSession();
        Assert.True(page.CanConnect);
        Assert.False(page.HasSetupError);
    }

    [Fact]
    public async Task RealtimeWorkerFailureKeepsTextAndPlaybackAvailableUntilRetry()
    {
        using var fixture = new Fixture(dedicated: true);
        var session = fixture.LegacySession();
        await fixture.InstallAsync(session);
        var page = (VoiceChatViewModel)fixture.Page;
        var configured = JsonSerializer.Serialize(new { type = "realtime.configured" });
        await fixture.ReceiveAsync(configured);
        Assert.Equal("Ready", page.ConnectionStatus);

        var failure = new InvalidOperationException("private microphone detail");
        Assert.NotNull(fixture.CaptureFailure);
        fixture.CaptureFailure(failure);

        Assert.Same(session, fixture.Current);
        Assert.Equal("Microphone unavailable", page.ConnectionStatus);
        Assert.DoesNotContain("Listening", page.TranscriptPreview);
        Assert.DoesNotContain(failure.Message, page.SetupError);
        Assert.DoesNotContain(fixture.Diagnostics, value => value.Contains(failure.Message));
        await page.SendTextMessage("Continue by text");
        Assert.Equal(1, fixture.Replays);
        await fixture.ReceiveAsync(JsonSerializer.Serialize(new { type = "response.output_audio.delta", delta = "AQI=" }));
        Assert.Equal(1, fixture.RealtimeFragments);

        await fixture.ReceiveAsync(configured);
        Assert.Equal("Ready", page.ConnectionStatus);
        Assert.False(page.HasSetupError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedRecordingFailureCannotOverwriteRetryOrReplacement(bool replaceCall)
    {
        using var fixture = new Fixture(dedicated: true);
        await fixture.InstallAsync(fixture.LegacySession());
        var page = (VoiceChatViewModel)fixture.Page;
        var configured = JsonSerializer.Serialize(new { type = "realtime.configured" });
        await fixture.ReceiveAsync(configured);
        Assert.NotNull(fixture.CaptureFailure);
        fixture.DelayNextDispatch = true;
        fixture.CaptureFailure(new InvalidOperationException("old microphone"));
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));

        if (replaceCall)
        {
            await fixture.CloseAsync();
            await fixture.InstallAsync(fixture.LegacySession());
        }

        await fixture.ReceiveAsync(configured);
        fixture.ReleaseDispatcher();

        Assert.Equal("Ready", page.ConnectionStatus);
        Assert.False(page.HasSetupError);
        Assert.DoesNotContain(fixture.Diagnostics, value => value.Contains("component=Capture"));
    }

    [Fact]
    public async Task RealtimeCaptureRetryClearsTheMicrophoneWarning()
    {
        using var fixture = new Fixture(dedicated: true);
        await fixture.InstallAsync(fixture.LegacySession());
        var page = (VoiceChatViewModel)fixture.Page;
        var configured = JsonSerializer.Serialize(new { type = "realtime.configured" });
        fixture.StartCapture = () => throw new InvalidOperationException();
        await fixture.ReceiveAsync(configured);
        Assert.True(page.HasSetupError);

        fixture.StartCapture = () => Task.CompletedTask;
        await fixture.ReceiveAsync(configured);

        Assert.Equal("Ready", page.ConnectionStatus);
        Assert.False(page.HasSetupError);
        Assert.Equal(2, fixture.AudioStarts);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PreviousWorkerFailureDuringRetryCannotOverrideReadyOrStartSupersededCapture(bool beforeReady, bool superseded)
    {
        using var fixture = new Fixture(dedicated: true);
        await fixture.InstallAsync(fixture.LegacySession());
        var page = (VoiceChatViewModel)fixture.Page;
        var configured = JsonSerializer.Serialize(new { type = "realtime.configured" });
        await fixture.ReceiveAsync(configured);
        var previousFailure = fixture.CaptureFailure;
        Assert.NotNull(previousFailure);

        // Pause either at the received event or after publishing Ready, before opening the microphone.
        if (beforeReady)
            fixture.DelayNextDispatch = true;
        else
            page.PropertyChanged += HoldRetry;

        void HoldRetry(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
        {
            if (change.PropertyName != nameof(page.ConnectionStatus) || page.ConnectionStatus != "Ready")
                return;

            page.PropertyChanged -= HoldRetry;
            fixture.DelayNextDispatch = true;
        }

        var retry = fixture.ReceiveAsync(configured);
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, fixture.AudioStarts);
        previousFailure(new IOException("old worker"));
        if (superseded)
            await fixture.ReceiveAsync(configured);

        fixture.ReleaseDispatcher();
        await retry.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal("Ready", page.ConnectionStatus);
        Assert.False(page.HasSetupError);
        Assert.Equal(2, fixture.AudioStarts);
        Assert.DoesNotContain(fixture.Diagnostics, value => value.Contains("component=Capture"));

        Assert.NotNull(fixture.CaptureFailure);
        fixture.CaptureFailure(new IOException("current worker"));
        Assert.Equal("Microphone unavailable", page.ConnectionStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposeDuringHangupLeavesCleanupWithTheClosingCall(bool live)
    {
        using var fixture = new Fixture(dedicated: true);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await fixture.InstallAsync(live ? fixture.Session(false) : fixture.LegacySession(closing.Task));
        if (live)
        {
            fixture.EnableFinalReport();
            fixture.BlockReport = true;
        }

        var page = (VoiceChatViewModel)fixture.Page;
        page.ConnectionStatus = "Ready";
        var lifetime = Assert.Single(fixture.Lifetimes).Token;
        var end = page.EndSession();
        if (live)
            await fixture.ReportEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        else
            Assert.Equal(1, fixture.OldCloses);

        page.Dispose();
        Assert.True(lifetime.IsCancellationRequested);
        fixture.ReleaseReport.TrySetResult();
        closing.SetResult();
        await end.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Null(fixture.Current);
        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(1, fixture.OldDisposes);
        Assert.False(page.CanConnect);
    }

    [Fact]
    public async Task LateRealtimeInputFailureCannotAffectAReplacementCall()
    {
        using var fixture = new Fixture(dedicated: true);
        await fixture.InstallAsync(fixture.LegacySession());
        var page = (VoiceChatViewModel)fixture.Page;
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.StartCapture = () => pending.Task;
        var configured = JsonSerializer.Serialize(new { type = "realtime.configured" });
        var receive = fixture.ReceiveAsync(configured);
        Assert.Equal(1, fixture.AudioStarts);

        await fixture.CloseAsync();
        var next = fixture.LegacySession();
        await fixture.InstallAsync(next);
        fixture.StartCapture = () => Task.CompletedTask;
        await fixture.ReceiveAsync(configured);
        pending.SetException(new InvalidOperationException("old microphone"));
        await receive;

        Assert.Same(next, fixture.Current);
        Assert.Equal(2, fixture.AudioStarts);
        Assert.Equal("Ready", page.ConnectionStatus);
        Assert.False(page.HasSetupError);
        Assert.DoesNotContain(page.Messages, value => value.Contains("old microphone"));
    }

    [Fact]
    public async Task QueuedTimerUpdateCannotOverwriteAReplacementCall()
    {
        using var fixture = new Fixture(dedicated: false);
        await fixture.InstallAsync(fixture.LegacySession());
        var page = (ChatPageViewModel)fixture.Page;
        fixture.DelayNextDispatch = true;
        fixture.PageType.GetMethod("StartRealtimeCallTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));

        await fixture.CloseAsync();
        await fixture.InstallAsync(fixture.LegacySession());
        page.RealtimeCallDurationText = "01:23";
        fixture.ReleaseDispatcher();

        Assert.Equal("01:23", page.RealtimeCallDurationText);
        await fixture.CloseAsync();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SilentToolResponseReleasesExactlyItsOwnContinuationAfterAnyQueuedAudio(bool dedicated, bool previousAudio)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.LegacySession());
        var limit = TimeSpan.FromSeconds(4);
        Task Receive(object payload) =>
            fixture.ReceiveAsync(JsonSerializer.Serialize(payload)).WaitAsync(limit);

        if (previousAudio)
        {
            await Receive(new { type = "response.output_audio.delta", response_id = "prior", delta = "AQI=" });
            await Receive(new { type = "response.done", response = new { id = "prior", status = "completed" } });
        }

        // Some providers send no response.created for the next tool-only response.
        await Receive(new
        {
            type = "response.done",
            response = new
            {
                id = "result",
                status = "completed",
                output = new[] { new { type = "function_call", status = "completed", name = "get_current_weather" } }
            }
        });
        await Receive(new
        {
            type = "realtime.response.continuation.waiting_for_playback",
            reason = "tool_outputs_ready", responseId = "result", continuationId = "ready", playbackCancellation = true
        });
        if (previousAudio)
        {
            await fixture.Waiting.Task.WaitAsync(limit);
            Assert.False(fixture.Completed.Task.IsCompleted);
            fixture.Drained.SetResult();
        }

        Assert.Equal("ready", await fixture.Completed.Task.WaitAsync(limit));
        Assert.Equal(previousAudio, fixture.Waiting.Task.IsCompleted);
        Assert.False(fixture.Cancelled.Task.IsCompleted);
        Assert.Equal(0, fixture.Replays);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, "cancelled")]
    [InlineData(true, "cancelled")]
    [InlineData(false, "failed")]
    [InlineData(true, "failed")]
    public async Task RealtimeInterruptionClearsOutputWithoutReplayingTextOrApprovals(bool dedicated, string? status)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.LegacySession());
        var limit = TimeSpan.FromSeconds(4);
        Task Receive(object payload) =>
            fixture.ReceiveAsync(JsonSerializer.Serialize(payload)).WaitAsync(limit);

        static object Audio(string response) => new { type = "response.output_audio.delta", response_id = response, delta = "AQI=" };
        static object Wait(string response) => new
        {
            type = "realtime.response.continuation.waiting_for_playback",
            responseId = response, continuationId = response, playbackCancellation = true
        };

        var clears = fixture.RealtimeClears;
        await Receive(Audio("explanation"));
        await Receive(Wait("explanation"));
        await fixture.Waiting.Task.WaitAsync(limit);
        if (status == null)
            await Receive(new { type = "input_audio_buffer.speech_started" });
        else
            await Receive(new { type = "response.done", response = new { id = "explanation", status } });
        Assert.Equal("explanation", await fixture.Cancelled.Task.WaitAsync(limit));
        Assert.Equal(clears + 1, fixture.RealtimeClears);
        await Receive(Audio("explanation"));
        await Receive(Audio("clarification"));
        await Receive(new { type = "response.done", response = new { id = "explanation", status = "cancelled" } });
        Assert.Equal(clears + 1, fixture.RealtimeClears);
        Assert.Equal(2, fixture.RealtimeFragments);
        Assert.False(fixture.Completed.Task.IsCompleted);
        fixture.Drained.SetResult();
        await Receive(Wait("clarification"));
        Assert.Equal("clarification", await fixture.Completed.Task.WaitAsync(limit));
        Assert.Equal(0, fixture.Replays);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task RealtimeProviderErrorReleasesOnlyAnUnconfiguredCall(bool dedicated, bool configuring)
    {
        using var fixture = new Fixture(dedicated);
        var session = fixture.LegacySession();
        await fixture.InstallAsync(session);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var field = dedicated ? "_connectionStatus" : "_realtimeCallStatus";
        fixture.PageType.GetField(field, flags)!.SetValue(fixture.Page, configuring ? "Configuring" : "Ready");
        var payload = """{"type":"error","data":"OperationNotSupported PRIVATE_PROVIDER_DETAIL"}""";

        await fixture.ReceiveAsync(payload).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(configuring ? 1 : 0, fixture.OldCloses);
        Assert.Equal(configuring ? 1 : 0, fixture.OldDisposes);
        Assert.Equal(!configuring, fixture.Coordinator.IsActive);
        if (fixture.Page is VoiceChatViewModel page)
        {
            Assert.Equal(configuring, page.HasSetupError);
            Assert.Equal(configuring, page.CanConnect);
            if (configuring)
            {
                Assert.Contains("another model", page.SetupError);
                Assert.DoesNotContain("PRIVATE_PROVIDER_DETAIL", page.SetupError);
                Assert.DoesNotContain("PRIVATE_PROVIDER_DETAIL", page.CombinedMessagesText);
            }
        }
        else if (configuring)
        {
            var notification = Assert.Single(fixture.Notifications);
            Assert.Contains("another model", notification);
            Assert.DoesNotContain("PRIVATE_PROVIDER_DETAIL", notification);
        }
        else
        {
            Assert.Equal("OperationNotSupported PRIVATE_PROVIDER_DETAIL", Assert.Single(fixture.Notifications));
        }
    }

    [Fact]
    public async Task SetupErrorAcceptedBeforeTransferCannotNotifyOrStopAudioAgain()
    {
        using var fixture = new Fixture(dedicated: false);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = fixture.LegacySession(closing.Task);
        await fixture.InstallAsync(session);
        var page = (ChatPageViewModel)fixture.Page;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        fixture.PageType.GetField("_realtimeCallStatus", flags)!.SetValue(page, "Configuring");
        var error = JsonSerializer.SerializeToElement(new { type = "error", data = "PRIVATE_PROVIDER_DETAIL" });

        // Transfer starts after the first shutdown check, before the accepted error is dispatched.
        var transfer = fixture.Coordinator.AcquireAsync(new object(), () => Task.CompletedTask, CancellationToken.None);
        try
        {
            Assert.False(transfer.IsCompleted);
            Assert.Same(session, fixture.Current);
            Assert.Equal("Configuring", page.RealtimeCallStatus);
            await page.HandleRealtimeVoiceErrorAsync(error, session).WaitAsync(TimeSpan.FromSeconds(2));

            Assert.Empty(fixture.Notifications);
            Assert.Equal(1, fixture.AudioStops);
            Assert.Equal(1, fixture.RealtimeClears);
        }
        finally
        {
            closing.TrySetResult();
            await transfer.WaitAsync(TimeSpan.FromSeconds(3));
        }

        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(1, fixture.OldDisposes);
        Assert.True(fixture.Coordinator.IsActive);
    }

    [Fact]
    public async Task LateSetupErrorCannotNotifyForAReplacementCall()
    {
        using var fixture = new Fixture(dedicated: false);
        var session = fixture.LegacySession();
        await fixture.InstallAsync(session);
        await fixture.CloseAsync();
        var replacement = fixture.LegacySession();
        await fixture.InstallAsync(replacement);
        var page = (ChatPageViewModel)fixture.Page;
        var error = JsonSerializer.SerializeToElement(new { type = "error", data = "PRIVATE_PROVIDER_DETAIL" });

        await page.HandleRealtimeVoiceErrorAsync(error, session);

        Assert.Empty(fixture.Notifications);
        Assert.Same(replacement, fixture.Current);
        Assert.Equal(1, fixture.OldCloses);
        Assert.True(fixture.Coordinator.IsActive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BlockedFinalReportHasIndependentDeadlineAndStillAttemptsClose(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.Session(false));
        fixture.Live.StopAudio(); // Disable periodic reports; isolate the final report path.
        fixture.EnableFinalReport();
        fixture.BlockReport = true;

        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var closing = fixture.CloseAsync();

        try
        {
            await fixture.ReportEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.True(fixture.AudioStops > 0);
            await closing.WaitAsync(TimeSpan.FromSeconds(6));

            Assert.InRange(elapsed.Elapsed.TotalSeconds, 3.5, 6);
            Assert.True(fixture.ReportToken.IsCancellationRequested);
            Assert.True(fixture.CloseToken.CanBeCanceled);
            Assert.False(fixture.CloseToken.IsCancellationRequested);
            Assert.Equal(FinalReportOrder, fixture.Order);
            Assert.Equal(1, fixture.OldCloses);
            Assert.Equal(1, fixture.OldDisposes);
            Assert.Null(fixture.Current);
            Assert.False(fixture.Coordinator.IsActive);
        }
        finally
        {
            fixture.ReleaseReport.TrySetResult();
            await closing;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateFinalReportFailureCannotStopReplacement(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.Session(false));
        fixture.Live.StopAudio();
        fixture.EnableFinalReport();
        fixture.BlockReport = true;

        var closing = fixture.CloseAsync();
        await fixture.ReportEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        fixture.Coordinator.Release(fixture.Page);

        var replacement = fixture.Session(true);
        await fixture.InstallAsync(replacement);

        var stops = fixture.AudioStops;
        fixture.ReleaseReport.SetException(new IOException("OLD_REPORT_DETAIL"));
        await closing.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Same(replacement, fixture.Current);
        Assert.True(fixture.Live.Ready);
        Assert.Empty(fixture.Live.Error);
        Assert.Equal(stops, fixture.AudioStops);
        Assert.Equal(0, fixture.NewCloses);
        Assert.Equal(0, fixture.NewDisposes);
        Assert.True(fixture.Coordinator.IsActive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyRealtimeStillClosesWithoutLivePlaybackReporting(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.LegacySession());
        await fixture.CloseAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(fixture.ReportEntered.Task.IsCompleted);
        Assert.True(fixture.AudioStops > 0);
        Assert.True(fixture.CloseToken.CanBeCanceled);
        Assert.False(fixture.CloseToken.IsCancellationRequested);
        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(1, fixture.OldDisposes);
        Assert.Null(fixture.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuccessfulFinalReportPrecedesOneClose(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.Session(false));
        fixture.EnableFinalReport();
        await fixture.CloseAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(fixture.ReportToken.CanBeCanceled);
        Assert.Equal(FinalReportOrder, fixture.Order);
        Assert.Equal(1, fixture.OldCloses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CurrentLiveCaptureFailureReportsTypedSafeDiagnosticAndPersistentErrorThenCloses(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.Session(false));
        await fixture.SendAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(1, fixture.OldDisposes);
        Assert.Contains("microphone connection failed", fixture.Live.Error);
        Assert.DoesNotContain("PRIVATE", fixture.Live.Error);

        var diagnostic = Assert.Single(fixture.Diagnostics, x => x.Contains("component=CaptureSend"));

        Assert.Contains("exception=IOException", diagnostic);
        Assert.DoesNotContain("PRIVATE", diagnostic);
        Assert.Null(fixture.Current);
        Assert.False(fixture.Live.Ready);
        Assert.True(fixture.Live.Enabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedOldFailureDispatchCannotReportOrCloseAfterOldEndAndNewStart(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.Session(false));
        fixture.DelayNextDispatch = true;

        var failedSend = fixture.SendAsync();
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await fixture.CloseAsync().WaitAsync(TimeSpan.FromSeconds(3));

        var replacement = fixture.Session(true);
        await fixture.InstallAsync(replacement);

        var stops = fixture.AudioStops;
        fixture.ReleaseDispatcher();
        await failedSend.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(replacement, fixture.Current);
        Assert.True(fixture.Live.Ready);
        Assert.Empty(fixture.Live.Error);
        Assert.Equal(0, fixture.NewCloses);
        Assert.Equal(0, fixture.NewDisposes);
        Assert.Equal(stops, fixture.AudioStops);
        Assert.DoesNotContain(fixture.Diagnostics, x => x.Contains("component=CaptureSend"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SessionBoundLateCloseCannotMuteStopOrDisposeReplacement(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        var old = fixture.Session(false);
        await fixture.InstallAsync(old);
        await fixture.CloseAsync(old).WaitAsync(TimeSpan.FromSeconds(3));

        var replacement = fixture.Session(true);
        await fixture.InstallAsync(replacement);

        var stops = fixture.AudioStops;
        await fixture.CloseAsync(old).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(replacement, fixture.Current);
        Assert.True(fixture.Live.Ready);
        Assert.Empty(fixture.Live.Error);
        Assert.Equal(stops, fixture.AudioStops);
        Assert.Equal(0, fixture.NewCloses);
        Assert.Equal(0, fixture.NewDisposes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThrowingDisposeClearsCapturedOwnershipAndReportsOnlySafeCleanupError(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.Session(false));
        fixture.ThrowOldDispose = true;
        await fixture.CloseAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Null(fixture.Current);
        Assert.False(fixture.Coordinator.IsActive);
        Assert.False(fixture.Live.Ready);
        Assert.Equal("Disconnected", fixture.Live.Status);
        Assert.Contains("local cleanup could not complete", fixture.Live.Error);
        Assert.DoesNotContain("PRIVATE", fixture.Live.Error);

        var diagnostic = Assert.Single(fixture.Diagnostics, x => x.Contains("component=Cleanup"));

        Assert.Contains("exception=IOException", diagnostic);
        Assert.DoesNotContain("PRIVATE", diagnostic);

        // A failure did not strand the view in Ending or keep its close gate held.
        var replacement = fixture.Session(true);
        await fixture.InstallAsync(replacement);
        await fixture.CloseAsync(replacement).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Null(fixture.Current);
        Assert.False(fixture.Coordinator.IsActive);
        Assert.Equal(1, fixture.NewDisposes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChatReceiveFailureCannotNotifyOrCloseAReplacementCall(bool replace)
    {
        using var fixture = new Fixture(dedicated: false);
        var session = fixture.Session(false, failReceive: true);
        await fixture.InstallAsync(session);
        fixture.DelayNextDispatch = true;
        var page = (ChatPageViewModel)fixture.Page;
        var prematureRestart = false;
        page.PropertyChanged += (_, _) =>
        {
            if (ReferenceEquals(session, fixture.Current) && page.CanStartRealtimeCall)
                prematureRestart = true;
        };
        var failing = fixture.ReceiveChatAsync(session);
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));

        if (replace)
        {
            await fixture.CloseAsync(session).WaitAsync(TimeSpan.FromSeconds(3));
            await fixture.InstallAsync(fixture.Session(true));
        }

        fixture.ReleaseDispatcher();
        await failing.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(1, fixture.OldDisposes);
        Assert.Equal(0, fixture.NewCloses);
        Assert.Equal(0, fixture.NewDisposes);
        Assert.Equal(replace, fixture.Live.Ready);
        Assert.Equal(replace ? string.Empty : "Receive failed", fixture.Live.Error);
        if (replace)
            Assert.Empty(fixture.Notifications);
        else
        {
            Assert.Equal("Voice call disconnected: Receive failed", Assert.Single(fixture.Notifications));
            Assert.True(page.CanStartRealtimeCall);
        }

        Assert.False(prematureRestart);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChatReleasesTheCallWhenTheTransportStopsItsOwnReceive(bool disposed)
    {
        using var fixture = new Fixture(dedicated: false);
        var session = fixture.Session(false);
        await fixture.InstallAsync(session);
        fixture.ReceiveTermination = disposed ? new ObjectDisposedException("session") : new OperationCanceledException();

        await fixture.ReceiveChatAsync(session).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Null(fixture.Current);
        Assert.Empty(fixture.Notifications);
        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(1, fixture.OldDisposes);
        Assert.True(((ChatPageViewModel)fixture.Page).CanStartRealtimeCall);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedReceiveFailureOnlyAffectsTheCallThatFailed(bool replace)
    {
        using var fixture = new Fixture(dedicated: true);
        var page = (VoiceChatViewModel)fixture.Page;
        var session = fixture.Session(false, failReceive: true);
        await fixture.InstallAsync(session);
        fixture.DelayNextDispatch = true;

        bool? canRestartDuringFailure = null;
        page.Messages.CollectionChanged += (_, _) =>
        {
            if (page.Messages.LastOrDefault()?.Contains("Receive failed") == true)
                canRestartDuringFailure = page.StartSessionCommand.CanExecute(null);
        };

        var loop = typeof(VoiceChatViewModel).GetMethod("ReceiveLoopAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var failing = (Task)loop.Invoke(page, [session, fixture.Lifetimes.Single().Token])!;
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));

        if (replace)
        {
            await page.EndSession().WaitAsync(TimeSpan.FromSeconds(3));
            await fixture.InstallAsync(fixture.Session(true));
        }

        fixture.ReleaseDispatcher();
        await failing.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(0, fixture.NewCloses);
        Assert.Equal(replace, fixture.Live.Ready);
        Assert.Equal(replace ? string.Empty : "Receive failed", fixture.Live.Error);
        if (replace)
        {
            Assert.Null(canRestartDuringFailure);
            Assert.DoesNotContain(page.Messages, message => message.Contains("Receive failed"));
        }
        else
        {
            Assert.False(canRestartDuringFailure);
            Assert.True(page.StartSessionCommand.CanExecute(null));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ExplicitHangupDuringTransferStillClearsRealtimeHistory(bool leavingPage, bool socketClosed)
    {
        using var fixture = new Fixture(dedicated: true);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await fixture.InstallAsync(fixture.LegacySession(closing.Task));
        var page = (VoiceChatViewModel)fixture.Page;
        page.BackgroundModeEnabled = false;
        page.ConnectionStatus = "Ready";
        page.MessageText = "unfinished";
        page.Messages.Add("old message");
        page.AudioMessages.Add("old audio");

        var transfer = fixture.Coordinator.AcquireAsync(new object(), () => Task.CompletedTask, CancellationToken.None);
        Assert.Equal(1, fixture.OldCloses);
        if (socketClosed)
        {
            fixture.DelayNextDispatch = true;
            closing.SetResult();
            await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }

        Assert.True(page.EndSessionCommand.CanExecute(null));
        var hangup = leavingPage ? page.HandlePageNavigatedFromAsync() : page.EndSessionCommand.ExecuteAsync(null);
        if (socketClosed)
            fixture.ReleaseDispatcher();
        else
            closing.SetResult();

        await Task.WhenAll(transfer, hangup).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(page.CanConnect);
        Assert.Equal(1, fixture.OldCloses);
        Assert.Equal(1, fixture.OldDisposes);
        Assert.Empty(page.Messages);
        Assert.Empty(page.AudioMessages);
        Assert.Empty(page.MessageText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedVoiceHangupPreservesTheNextCallAndItsDraft(bool live)
    {
        using var fixture = new Fixture(dedicated: true);
        await fixture.InstallAsync(fixture.LegacySession());
        var page = (VoiceChatViewModel)fixture.Page;
        page.ConnectionStatus = "Ready";
        page.Messages.Add("old call");
        page.AudioMessages.Add("old audio");
        page.DisplayContent.Add(new() { Type = "text", Text = "old output" });
        fixture.DelayWhenConnectable = true;

        var ending = page.EndSession();
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Null(fixture.Current);
        Assert.True(page.StartSessionCommand.CanExecute(null));
        Assert.Empty(page.Messages);
        Assert.Empty(page.AudioMessages);
        Assert.Empty(page.DisplayContent);

        var next = live ? fixture.Session(true) : fixture.LegacySession();
        await fixture.InstallAsync(next);
        page.ConnectionStatus = "Ready";
        page.MessageText = "new draft";
        page.Messages.Add("new call");
        var stops = fixture.AudioStops;

        fixture.ReleaseDispatcher();
        await ending.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(next, fixture.Current);
        Assert.True(fixture.Coordinator.IsActive);
        Assert.Equal(stops, fixture.AudioStops);
        Assert.Equal("Ready", page.ConnectionStatus);
        Assert.Equal("new draft", page.MessageText);
        Assert.Contains("new call", page.Messages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedOldCleanupUiCannotReportStopOrReleaseReplacement(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.Session(false));
        fixture.ThrowOldDispose = true;
        fixture.DelayNextDispatch = true;

        var closing = fixture.CloseAsync();
        await fixture.DispatcherQueued.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Null(fixture.Current);

        var replacement = fixture.Session(true);
        await fixture.InstallAsync(replacement);

        var stops = fixture.AudioStops;
        fixture.ReleaseDispatcher();
        await closing.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Same(replacement, fixture.Current);
        Assert.True(fixture.Coordinator.IsActive);
        Assert.True(fixture.Live.Ready);
        Assert.Empty(fixture.Live.Error);
        Assert.Equal(stops, fixture.AudioStops);
        Assert.Equal(0, fixture.NewCloses);
        Assert.Equal(0, fixture.NewDisposes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpectedCaptureCancellationReportsNoFailureAndPerformsNoFailureClose(bool dedicated)
    {
        using var fixture = new Fixture(dedicated);
        await fixture.InstallAsync(fixture.Session(false));
        fixture.CancelSend = true;
        await fixture.SendAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Empty(fixture.Live.Error);
        Assert.Empty(fixture.Diagnostics);
        Assert.Equal(0, fixture.OldCloses);
        Assert.Equal(0, fixture.OldDisposes);
    }
}
