using Gaia.Sdk.Core;
using Gaia.Sdk.Voice;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using System.Net;
using System.Text.Json;
using System.Threading.Channels;

namespace GaiaDesktop.Tests;

public sealed class LiveVoiceRecoveryTests
{
    [Fact]
    public async Task ReplacementReauthorizesPreservesMuteAndNeverReplaysInputOrEnablesRecording()
    {
        var first = new Session();
        var next = new Session();
        var authorized = 0;
        var connected = 0;
        var interrupted = 0;
        await using var session = new RecoveringLiveVoiceSession(first, (id, token) =>
        {
            Assert.Equal("session", id);
            connected++;

            return Task.FromResult<ILiveVoiceSession>(next);
        }, (id, token) =>
        {
            Assert.Equal("session", id);
            authorized++;

            return Task.CompletedTask;
        }, delays: [TimeSpan.Zero]);
        session.Recovering += () => interrupted++;
        await ConfigureAsync(session, first);
        await session.SetMicrophoneMutedAsync(true);
        await session.SetOutputMutedAsync(true);
        await session.SetRecordingAsync(true);
        await session.SendAudioAsync([1, 2]);

        var uncertain = session.SendTextAsync("an accepted task may already be running", "openai");
        first.Disconnect();
        next.Ready();
        await session.ReceiveAsync();
        await Assert.ThrowsAsync<IOException>(() => uncertain);

        Assert.Equal(1, connected);
        Assert.Equal(1, authorized);
        Assert.Equal(1, interrupted);
        Assert.True(first.Disposed);
        Assert.True(session.IsOpen);
        Assert.True(next.MicrophoneMuted);
        Assert.True(next.OutputMuted);
        Assert.Empty(next.Audio);
        Assert.Empty(next.Text);
        Assert.Empty(next.Recordings);
        Assert.Equal("session", session.SessionId);
    }

    [Fact]
    public async Task LateCaptureFailureCannotRetireReplacementDuringHandoff()
    {
        var first = new Session { AudioWrite = Task.FromException(new IOException("capacity")) };
        var next = new Session();
        var failureSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var recovering = 0;
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) => Task.FromResult<ILiveVoiceSession>(next),
            (_, _) => Task.CompletedTask, delays: [TimeSpan.Zero], diagnostic: (phase, _) =>
            {
                if (phase != "capture_send") return;

                failureSeen.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            });
        session.Recovering += () => recovering++;
        await ConfigureAsync(session, first);
        var capture = Task.Run(() => session.SendAudioAsync([1, 2]));
        try
        {
            await failureSeen.Task.WaitAsync(TimeSpan.FromSeconds(3));
            first.Disconnect();
            next.Ready();
            await session.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            release.Set();
        }

        await capture;
        await session.SendAudioAsync([3, 4]);
        Assert.Equal(1, recovering);
        Assert.False(next.Disposed);
        Assert.Equal(new byte[] { 3, 4 }, Assert.Single(next.Audio));
    }

    [Fact]
    public async Task DisposedWritesFromRetiredTransportDoNotEndTheRecoveredCall()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new Session { AudioWrite = pending.Task, PlaybackWrite = pending.Task };
        var next = new Session();
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) => Task.FromResult<ILiveVoiceSession>(next),
            (_, _) => Task.CompletedTask, delays: [TimeSpan.Zero]);
        await ConfigureAsync(session, first);

        var capture = session.SendAudioAsync([1, 2]);
        var playback = session.ReportPlaybackAsync(new(1, 0, 0, 0));
        first.Disconnect();
        next.Ready();
        await session.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(first.Disposed);

        pending.SetException(new ObjectDisposedException("retired socket"));
        await Task.WhenAll(capture, playback);
        await session.SendAudioAsync([3, 4]);
        Assert.False(next.Disposed);
        Assert.Equal(new byte[] { 3, 4 }, Assert.Single(next.Audio));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndingCallFencesLateConnectionAndDoesNotCancelAcceptedTasks(bool dispose)
    {
        var first = new Session();
        var late = new Session();
        var connecting = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<ILiveVoiceSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var session = new RecoveringLiveVoiceSession(first, (id, token) =>
        {
            connecting.TrySetResult(token);

            return release.Task;
        }, (_, _) => Task.CompletedTask, delays: [TimeSpan.Zero]);
        await ConfigureAsync(session, first);
        first.Disconnect();

        var receiving = session.ReceiveAsync();
        var reconnectToken = await connecting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(reconnectToken.IsCancellationRequested);

        var ending = dispose ? session.DisposeAsync().AsTask() : session.CloseAsync("user_ended");
        // Signal the pending reconnect synchronously, even if its transport ignores cancellation.
        Assert.True(reconnectToken.IsCancellationRequested);
        await ending.WaitAsync(TimeSpan.FromSeconds(3));

        release.SetResult(late);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving.WaitAsync(TimeSpan.FromSeconds(3)));

        Assert.False(session.IsOpen);
        Assert.True(late.Disposed);
        Assert.Equal(0, late.ConfigureCount);
        Assert.Equal(0, first.ApprovalCalls);
        Assert.Equal(0, late.ApprovalCalls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task RevokedOrMissingSessionStopsBeforeAnotherProviderConnection(HttpStatusCode status)
    {
        var first = new Session();
        var connections = 0;
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) =>
        {
            connections++;

            return Task.FromResult<ILiveVoiceSession>(new Session());
        }, (_, _) => throw new GaiaApiException("not authorized", status), delays: [TimeSpan.Zero]);
        await ConfigureAsync(session, first);
        first.Disconnect();
        await Assert.ThrowsAsync<GaiaApiException>(() => session.ReceiveAsync());

        Assert.Equal(0, connections);
    }

    [Fact]
    public async Task FailedReplacementHasFiniteBudgetAndNeverResendsConfigurationToAnOldSocket()
    {
        var first = new Session();
        var connections = 0;
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) =>
        {
            connections++;
            throw new IOException("offline");
        }, (_, _) => Task.CompletedTask, delays: [TimeSpan.Zero, TimeSpan.Zero]);
        await ConfigureAsync(session, first);
        first.Disconnect();
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ReceiveAsync());

        Assert.Equal(2, connections);
        Assert.Equal(1, first.ConfigureCount);
    }

    [Fact]
    public async Task ReadinessTimeoutIsBoundedAndDoesNotStartMicrophoneTransmission()
    {
        var first = new Session();
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) => throw new IOException("unavailable"), (_, _) => Task.CompletedTask, delays: [], startupTimeout: TimeSpan.FromMilliseconds(100));
        await session.ConfigureAsync(new() { Voice = "marin" });
        await session.SendAudioAsync([1, 2]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ReceiveAsync());

        Assert.Empty(first.Audio);
        Assert.True(first.Disposed);
    }

    [Fact]
    public async Task EndCallKeepsReceiveOpenForFinalEventsUntilTheCloseAcknowledgment()
    {
        var first = new Session
        {
            DrainClose = true
        };
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) => throw new IOException(), (_, _) => Task.CompletedTask);
        await ConfigureAsync(session, first);

        var closing = session.CloseAsync("user_ended");

        Assert.True(session.IsOpen);
        first.Event("voice.session.usage", new { complete = true });

        Assert.Contains("voice.session.usage", (await session.ReceiveAsync()).Text);
        first.Event("voice.session.closed", new { state = "closed" });

        Assert.Contains("voice.session.closed", (await session.ReceiveAsync()).Text);
        first.CloseCompleted.SetResult();
        await closing;

        Assert.False(session.IsOpen);
        Assert.Equal(0, first.ApprovalCalls);
    }

    [Fact]
    public async Task DisposeDuringCloseCancelsPendingReadAndAllowsLateAcknowledgment()
    {
        var first = new Session { DrainClose = true };
        var session = new RecoveringLiveVoiceSession(first, (_, _) => throw new IOException(), (_, _) => Task.CompletedTask);
        await ConfigureAsync(session, first);
        var receiving = session.ReceiveAsync();
        var closing = session.CloseAsync("user_ended");
        Assert.False(closing.IsCompleted);

        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        first.CloseCompleted.SetResult();
        await closing.WaitAsync(TimeSpan.FromSeconds(3));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving.WaitAsync(TimeSpan.FromSeconds(3)));

        await session.DisposeAsync();
        Assert.True(first.Disposed);
        Assert.False(session.IsOpen);
        Assert.Equal(RealtimeVoiceSessionMessageKind.Close, (await session.ReceiveAsync()).Kind);
    }

    [Fact]
    public async Task DisposeBeforeConfigurationCancelsWaitingReceiver()
    {
        var first = new Session();
        var session = new RecoveringLiveVoiceSession(first, (_, _) => throw new IOException(), (_, _) => Task.CompletedTask);
        var receiving = session.ReceiveAsync();
        Assert.False(receiving.IsCompleted);

        await session.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.True(first.Disposed);
        Assert.False(session.IsOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MediaRecoveryRetainsSessionAndUsesOnlyPermittedFallback(bool permitted)
    {
        var first = new Session();
        var next = new Session();
        await using var session = new RecoveringLiveVoiceSession(first, (id, _) =>
        {
            Assert.Equal("session", id);

            return Task.FromResult<ILiveVoiceSession>(next);
        }, (_, _) => Task.CompletedTask, delays: [TimeSpan.Zero], startupTimeout: TimeSpan.FromSeconds(1), websocketFallbackEnabled: permitted);
        await session.ConfigureAsync(new() { Voice = "marin", ClientTransports = ["webrtc", "websocket"], SupportsSubagents = true, SupportsAgentTeams = true });
        first.Ready();
        await session.ReceiveAsync();

        var receiving = session.ReceiveAsync();
        await session.RecoverMediaAsync();
        await session.SendAudioAsync([1, 2]);

        Assert.Empty(first.Audio);
        await Assert.ThrowsAsync<IOException>(() => session.SendTextAsync("do not send while media is unavailable", "openai"));
        await first.DisposedSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
        first.Disconnect();
        next.Ready();
        await receiving.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(first.Disposed);
        Assert.Equal(permitted ? "websocket" : "webrtc,websocket", string.Join(",", next.Configuration!.ClientTransports));
        Assert.True(next.Configuration.SupportsSubagents);
        Assert.True(next.Configuration.SupportsAgentTeams);
        Assert.Empty(next.Text);
        Assert.Empty(next.Audio);
        Assert.Empty(next.Recordings);
    }

    [Fact]
    public async Task TrackLossPreservesTheControlCloseBeforeReplacingTheSession()
    {
        var first = new Session();
        var connections = 0;
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) =>
        {
            connections++;
            throw new IOException("A terminal call must not reconnect.");
        }, (_, _) => Task.CompletedTask, delays: [TimeSpan.Zero], startupTimeout: TimeSpan.FromSeconds(1));
        await ConfigureAsync(session, first);

        var receiving = session.ReceiveAsync();
        await session.RecoverMediaAsync();
        first.Event("voice.session.closed", new { state = "closed", reason = "duration_limit" });

        var closed = await receiving.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Contains("voice.session.closed", closed.Text);
        Assert.False(session.IsOpen);
        Assert.Equal(0, connections);
        Assert.Empty(first.Audio);
        Assert.Equal(0, first.ApprovalCalls);
    }

    [Fact]
    public async Task ControlDisconnectDuringMediaRecoveryDoesNotBlockTheReadyReplacement()
    {
        var first = new Session();
        var next = new Session();
        var connections = 0;
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) =>
        {
            connections++;

            return Task.FromResult<ILiveVoiceSession>(next);
        }, (_, _) => Task.CompletedTask, delays: [TimeSpan.Zero], startupTimeout: TimeSpan.FromSeconds(1));
        await ConfigureAsync(session, first);

        var receiving = session.ReceiveAsync();
        await session.RecoverMediaAsync();
        first.Disconnect();
        next.Ready();
        await receiving.WaitAsync(TimeSpan.FromSeconds(2));
        await session.SetRecordingAsync(true);

        Assert.Equal(1, connections);
        Assert.True(first.Disposed);
        Assert.Equal([true], next.Recordings);
        Assert.Empty(next.Audio);
        Assert.Empty(next.Text);
        Assert.Equal(0, next.ApprovalCalls);
        await session.CloseAsync("user_ended");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndingPendingMediaRecoveryDoesNotReplaceOrRepeatActions(bool dispose)
    {
        var first = new Session();
        var connections = 0;
        var recovering = 0;
        var session = new RecoveringLiveVoiceSession(first, (_, _) =>
        {
            connections++;
            throw new IOException("An ended call must not reconnect.");
        }, (_, _) => Task.CompletedTask, delays: [TimeSpan.Zero], startupTimeout: TimeSpan.FromMilliseconds(100));
        session.Recovering += () => recovering++;
        await ConfigureAsync(session, first);
        await session.RecoverMediaAsync();
        await session.RecoverMediaAsync();

        Assert.Equal(1, recovering);

        if (dispose)
            await session.DisposeAsync();
        else
            await session.CloseAsync("user_ended");

        await Task.Delay(150);

        Assert.False(session.IsOpen);
        Assert.Equal(0, connections);
        Assert.Empty(first.Audio);
        Assert.Empty(first.Text);
        Assert.Equal(0, first.ApprovalCalls);

        if (!dispose)
            await session.DisposeAsync();
    }

    [Fact]
    public async Task TerminalSavedSessionStopsRecoveryBeforeAnotherConnection()
    {
        var first = new Session();
        var connections = 0;
        var reads = 0;
        await using var session = new RecoveringLiveVoiceSession(first, (_, _) =>
        {
            connections++;

            return Task.FromResult<ILiveVoiceSession>(new Session());
        }, (_, _) =>
        {
            reads++;
            throw new VoiceSessionClosedException();
        }, delays: [TimeSpan.Zero]);
        await ConfigureAsync(session, first);
        first.Disconnect();

        var message = await session.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(RealtimeVoiceSessionMessageKind.Close, message.Kind);
        Assert.False(session.IsOpen);
        Assert.True(first.Disposed);
        Assert.Equal(1, reads);
        Assert.Equal(0, connections);
        Assert.Empty(first.Audio);
        Assert.Equal(0, first.ApprovalCalls);
    }

    [Theory]
    [InlineData("active")]
    [InlineData("disconnected")]
    public void RecoveryUsesTheCurrentAuthorizedSessionIdentity(string status)
    {
        using var saved = JsonDocument.Parse(JsonSerializer.Serialize(new { session = new { sessionId = "session", conversationId = "conversation", status } }));
        VoiceClient.ValidateRecoveryState(saved.RootElement, "session", "conversation");

        Assert.Throws<InvalidDataException>(() => VoiceClient.ValidateRecoveryState(saved.RootElement, "another-session", "conversation"));
        Assert.Throws<InvalidDataException>(() => VoiceClient.ValidateRecoveryState(saved.RootElement, "session", "another-conversation"));
    }

    [Fact]
    public void ClosedRecoveryStateIsTerminalAndMalformedStateIsRejected()
    {
        using var saved = JsonDocument.Parse("{\"session\":{\"sessionId\":\"session\",\"conversationId\":\"conversation\",\"status\":\"closed\"}}");

        Assert.Throws<VoiceSessionClosedException>(() => VoiceClient.ValidateRecoveryState(saved.RootElement, "session", "conversation"));

        using var malformed = JsonDocument.Parse("{}");

        Assert.Throws<InvalidDataException>(() => VoiceClient.ValidateRecoveryState(malformed.RootElement, "session", "conversation"));
    }

    private static async Task ConfigureAsync(RecoveringLiveVoiceSession session, Session first)
    {
        await session.ConfigureAsync(new() { Voice = "marin" });
        first.Ready();
        await session.ReceiveAsync();
    }

    private sealed class Session : ILiveVoiceSession
    {
        private readonly Channel<RealtimeVoiceSessionMessage> incoming = Channel.CreateUnbounded<RealtimeVoiceSessionMessage>();
        private readonly TaskCompletionSource input = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DisposedSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CloseCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Disposed, MicrophoneMuted, OutputMuted, DrainClose;
        public int ConfigureCount, ApprovalCalls;
        public RealtimeVoiceConfigureOptions? Configuration;
        public List<byte[]> Audio = [];
        public Task AudioWrite = Task.CompletedTask;
        public Task PlaybackWrite = Task.CompletedTask;
        public List<string> Text = [];
        public List<bool> Recordings = [];

        public bool IsOpen => !Disposed;

        public string? SessionId => "session";

        public void Ready() => Event("voice.session.ready", new { restoredContext = true });

        public void Disconnect() => incoming.Writer.TryWrite(new() { Kind = RealtimeVoiceSessionMessageKind.Close });

        public void Event(string type, object payload) => incoming.Writer.TryWrite(new() { Kind = RealtimeVoiceSessionMessageKind.Text, Text = JsonSerializer.Serialize(new { version = 1, type, sessionId = SessionId, payload }) });

        public Task ConfigureAsync(RealtimeVoiceConfigureOptions options, CancellationToken cancellationToken = default)
        {
            Configuration = options;
            ConfigureCount++;

            return Task.CompletedTask;
        }

        public async Task<RealtimeVoiceSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default) => await incoming.Reader.ReadAsync(cancellationToken);

        public Task SetMicrophoneMutedAsync(bool muted, CancellationToken cancellationToken = default)
        {
            MicrophoneMuted = muted;

            return Task.CompletedTask;
        }

        public Task SetOutputMutedAsync(bool muted, CancellationToken cancellationToken = default)
        {
            OutputMuted = muted;

            return Task.CompletedTask;
        }

        public Task SetRecordingAsync(bool enabled, CancellationToken cancellationToken = default)
        {
            Recordings.Add(enabled);

            return Task.CompletedTask;
        }

        public Task SendAudioAsync(byte[] audio, CancellationToken cancellationToken = default)
        {
            Audio.Add(audio);

            return AudioWrite;
        }

        public Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default)
        {
            Text.Add(text);

            return input.Task;
        }

        public Task ReportPlaybackAsync(VoicePlaybackReport report, CancellationToken cancellationToken = default) => PlaybackWrite;

        public Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default)
        {
            ApprovalCalls++;

            return Task.CompletedTask;
        }

        public Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task CloseAsync(string reason, CancellationToken cancellationToken = default) => DrainClose ? CloseCompleted.Task : Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            DisposedSignal.TrySetResult();
            input.TrySetException(new IOException("Delivery is uncertain."));

            return ValueTask.CompletedTask;
        }
    }
}
