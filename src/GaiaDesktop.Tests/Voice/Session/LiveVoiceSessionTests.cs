using Gaia.Sdk.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.ViewModels.Voice;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Dto.Chat;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace GaiaDesktop.Tests;

public sealed partial class LiveVoiceSessionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfigureAdvertisesOnlyExplicitChildReviewSupport(bool supports)
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "call-chat", "saved-call");
        await session.ConfigureAsync(new() { SupportsSubagents = supports });
        using var sent = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        var payload = sent.RootElement.GetProperty("payload");
        Assert.Equal(supports, payload.GetProperty("clientCapabilities").TryGetProperty("subagents", out var advertised));
        Assert.False(payload.GetProperty("clientCapabilities").TryGetProperty("agentTeams", out _));
        if (supports) Assert.True(advertised.GetBoolean());
        Assert.Equal("call-chat", payload.GetProperty("conversationId").GetString());
        Assert.Equal("saved-call", payload.GetProperty("recoverSessionId").GetString());
    }

    [Fact]
    public async Task ConfigureAdvertisesAgentTeamsAfterExplicitCapabilityProbe()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "call-chat", "saved-call");
        await session.ConfigureAsync(new() { SupportsSubagents = true, SupportsAgentTeams = true });
        using var sent = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        var capabilities = sent.RootElement.GetProperty("payload").GetProperty("clientCapabilities");
        Assert.True(capabilities.GetProperty("agentTeams").GetBoolean());
    }

    [Fact]
    public async Task ManagedAzurePreservesCanonicalModelAndToolSelectionOnTheLiveSocket()
    {
        const string model = "azure:gpt-live-1.1";
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, model, "conversation", null);
        await session.ConfigureAsync(new()
        {
            Voice = "marin",
            Tools = [new() { Name = "find_work" }, new() { Name = "propose_routine" }]
        });
        using var sent = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        var payload = sent.RootElement.GetProperty("payload");
        Assert.Equal("voice.session.configure", sent.RootElement.GetProperty("type").GetString());
        Assert.Equal(model, payload.GetProperty("modelId").GetString());
        Assert.Equal(["find_work", "propose_routine"],
            payload.GetProperty("tools").EnumerateArray().Select(item => item.GetProperty("name").GetString()));
        socket.Ready(model: model);
        var response = await session.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("voice.session.ready", response.LiveEvent?.GetProperty("type").GetString());
    }

    private static readonly JsonSerializerOptions FragmentJsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [Fact]
    public async Task SenderDoesNotDependOnTheCreatingUiContext()
    {
        using var socket = new Socket();
        var ui = new PausedUiContext();
        var previous = SynchronizationContext.Current;
        LiveVoiceSession session;

        try
        {
            SynchronizationContext.SetSynchronizationContext(ui);
            session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        try
        {
            await ReadyAsync(session, socket).WaitAsync(TimeSpan.FromSeconds(2));
            await session.SendAudioAsync(new byte[1920]).WaitAsync(TimeSpan.FromSeconds(2));

            Assert.True(socket.Sent.Reader.TryRead(out var audio));
            Assert.NotEmpty(audio!);
            Assert.Equal(0, ui.Posts);
        }
        finally
        {
            // Release any captured continuation so the failing baseline can dispose.
            ui.Release();
            await session.DisposeAsync();
        }
    }

    [Fact]
    public async Task ReceiverDoesNotWaitForTheCallingUiContext()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var ui = new PausedUiContext();
        var previous = SynchronizationContext.Current;
        Task<RealtimeVoiceSessionMessage> reading;

        try
        {
            SynchronizationContext.SetSynchronizationContext(ui);
            reading = session.ReceiveAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        try
        {
            socket.Event("voice.audio.delta", 2, new { audioSequence = 1, audio = "AAAA" });

            var received = await reading.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.Contains("voice.audio.delta", received.Text);
            Assert.Equal(0, ui.Posts);
        }
        finally
        {
            ui.Release();
        }
    }

    private sealed class PausedUiContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Callback, object? State)> pending = new();
        public int Posts;

        public override void Post(SendOrPostCallback callback, object? state)
        {
            Interlocked.Increment(ref Posts);
            pending.Enqueue((callback, state));
        }

        public void Release()
        {
            while (pending.TryDequeue(out var item))
                item.Callback(item.State);
        }
    }

    [Fact]
    public async Task CallToolSelectionIsExplicitAndRecoveryRestoresTheSavedSelection()
    {
        foreach (var recovery in new string?[]
        {
            null,
            "saved-session"
        }

        )
        {
            using var socket = new Socket();
            await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", recovery);
            await session.ConfigureAsync(new() { Voice = "marin", Tools = [], VoiceInstructions = "Speak Spanish.", DelegationMode = "responses", Instructions = "Reasoning workflow" });

            using var command = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
            var payload = command.RootElement.GetProperty("payload");

            if (recovery == null)
                Assert.Equal(0, payload.GetProperty("tools").GetArrayLength());
            else
                Assert.False(payload.TryGetProperty("tools", out var tools) && tools.ValueKind != JsonValueKind.Null);

            if (recovery == null)
                Assert.Equal("Speak Spanish.", payload.GetProperty("voiceInstructions").GetString());
            else
                Assert.False(payload.TryGetProperty("voiceInstructions", out var guidance) && guidance.ValueKind != JsonValueKind.Null);

            if (recovery == null)
                Assert.Equal("responses", payload.GetProperty("delegationMode").GetString());
            else
                Assert.False(payload.TryGetProperty("delegationMode", out _));

            Assert.False(payload.TryGetProperty("instructions", out _));
        }
    }

    [Theory]
    [InlineData("Read this")]
    [InlineData("")]
    public async Task ImageDraftUploadsBeforeSendingAndRejectsConcurrentSubmission(string content)
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var data = new ImageData();
        var files = new ImageFiles();
        using var draft = new VoiceInputViewModel(data, files);
        draft.Bind(session, "session", true);
        draft.Text = content;

        var sending = draft.SendAsync(draft.Text, ["fixture.png"], []);
        var received = socket.Sent.Reader.ReadAsync().AsTask();
        await Task.WhenAny(sending, received).WaitAsync(TimeSpan.FromSeconds(3));

        if (sending.IsFaulted)
            await sending;

        using var command = JsonDocument.Parse(await received.WaitAsync(TimeSpan.FromSeconds(3)));

        Assert.Equal(8 * 1024 * 1024, files.Limit);
        Assert.Equal("session", data.UploadedSession);
        Assert.Equal("media-one", command.RootElement.GetProperty("payload").GetProperty("imageMediaIds")[0].GetString());
        await Assert.ThrowsAsync<InvalidOperationException>(() => draft.SendAsync(draft.Text, [], []));

        Assert.True(draft.Busy);
        Assert.Equal(content, draft.Text);
        socket.Event("voice.command.accepted", 2, new { }, command.RootElement.GetProperty("id").GetString());
        await session.ReceiveAsync();
        await sending;

        Assert.False(draft.Busy);
        Assert.Empty(draft.Text);
    }

    [Fact]
    public async Task CancelledUploadCannotEnterReplacementSessionOrClearItsDraft()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var upload = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var data = new ImageData
        {
            Wait = upload.Task
        };
        using var draft = new VoiceInputViewModel(data, new ImageFiles());
        draft.Bind(session, "session", true);
        draft.Text = "Earlier request";

        var sending = draft.SendAsync(draft.Text, ["fixture.png"], []);
        draft.Bind(session, "session", false);
        draft.Bind(session, "session", true);
        draft.Text = "Current request";
        upload.SetResult("obsolete-media");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);

        Assert.Equal("Current request", draft.Text);
        Assert.False(draft.Busy);
        Assert.False(socket.Sent.Reader.TryRead(out _));
    }

    [Fact]
    public async Task ImageInputSendsOnlyMediaReferencesAndWaitsForTheMatchingAcknowledgment()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var sending = session.SendInputAsync("Read the image", ["gaia-media-one", "gaia-media-two"]);
        var sent = await socket.Sent.Reader.ReadAsync();
        using var command = JsonDocument.Parse(sent);
        var payload = command.RootElement.GetProperty("payload");

        Assert.Equal("Read the image", payload.GetProperty("text").GetString());
        Assert.Equal<string>(["gaia-media-one", "gaia-media-two"], payload.GetProperty("imageMediaIds").EnumerateArray().Select(item => item.GetString()!));
        Assert.DoesNotContain("data:image", Encoding.UTF8.GetString(sent));
        Assert.False(sending.IsCompleted);
        socket.Event("voice.command.accepted", 2, new { }, command.RootElement.GetProperty("id").GetString());
        await session.ReceiveAsync();
        await sending;
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendInputAsync("Too many", ["1", "2", "3", "4", "5"]));

        Assert.False(socket.Sent.Reader.TryRead(out _));
    }

    [Fact]
    public async Task TypedInputWaitsForCurrentEpochAcknowledgmentAndDoesNotResend()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var sending = session.SendTextAsync("Read the current task", "openai");
        var sent = await socket.Sent.Reader.ReadAsync();
        using var command = JsonDocument.Parse(sent);
        var id = command.RootElement.GetProperty("id").GetString();

        Assert.False(sending.IsCompleted);
        socket.Event("voice.command.accepted", 2, new { }, id, epoch: 2);
        socket.Event("voice.command.accepted", 3, new { }, "another-command");
        await session.ReceiveAsync();

        Assert.False(sending.IsCompleted);
        socket.Event("voice.command.accepted", 4, new { }, id);
        await session.ReceiveAsync();
        await sending;

        Assert.False(socket.Sent.Reader.TryRead(out _));
    }

    [Fact]
    public async Task DisconnectRejectsUncertainInputAndLateReadyCannotResurrectClosedSession()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var sending = session.SendTextAsync("Check status", "openai");
        await socket.Sent.Reader.ReadAsync();
        socket.CloseFrame();

        Assert.Equal(RealtimeVoiceSessionMessageKind.Close, (await session.ReceiveAsync()).Kind);
        await Assert.ThrowsAsync<IOException>(() => sending);
    }

    [Fact]
    public async Task LocalEndSettlesRejectedInputWithoutSurfacingLateShutdownWarning()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var input = session.SendTextAsync("Check status", "openai");
        using var inputCommand = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        var ending = session.CloseAsync("User ended call");
        using var closeCommand = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        socket.Event("voice.error", 2, new { code = "context_injection_incomplete", message = "Session closed before injection completed", fatal = false }, inputCommand.RootElement.GetProperty("id").GetString());
        socket.Event("voice.command.accepted", 3, new { }, closeCommand.RootElement.GetProperty("id").GetString());

        using var accepted = JsonDocument.Parse((await session.ReceiveAsync()).Text!);

        Assert.Equal("voice.command.accepted", accepted.RootElement.GetProperty("type").GetString());
        await Assert.ThrowsAsync<IOException>(() => input);
        socket.Event("voice.session.closed", 4, new { state = "closed" });

        using var closed = JsonDocument.Parse((await session.ReceiveAsync()).Text!);

        Assert.Equal("voice.session.closed", closed.RootElement.GetProperty("type").GetString());
        await ending.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task UnknownTypedDeliveryTimesOutWithoutRepeatingTheInput()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null, TimeSpan.FromMilliseconds(100));
        await ReadyAsync(session, socket);
        await Assert.ThrowsAsync<IOException>(() => session.SendTextAsync("Check status", "openai"));
        await socket.Sent.Reader.ReadAsync();

        Assert.False(socket.Sent.Reader.TryRead(out _));
    }

    [Theory]
    [InlineData("foreign", "openai:gpt-live-1", "marin", 24000)]
    [InlineData("conversation", "wrong-model", "marin", 24000)]
    [InlineData("conversation", "openai:gpt-live-1", "alloy", 24000)]
    [InlineData("conversation", "openai:gpt-live-1", "marin", 16000)]
    public async Task EffectiveConfigurationMustMatchBeforeMicrophoneCanStart(
        string conversation,
        string model,
        string voice,
        int rate)
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await session.ConfigureAsync(new() { Voice = "marin" });
        socket.Ready(conversation, model, voice, rate);
        await Assert.ThrowsAsync<InvalidDataException>(() => session.ReceiveAsync());

        Assert.Null(session.SessionId);
    }

    [Fact]
    public async Task RejectedCommandsAndOversizedSerializedInputAreNotSuccessfulWrites()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);
        // Escaped control characters exceed the limit despite a small .NET string length.
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendTextAsync("x" + new string('\u0001', 3000), "openai"));

        Assert.False(socket.Sent.Reader.TryRead(out _));

        var sending = session.SendTextAsync("test", "openai");
        using var command = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        socket.Event("voice.error", 2, new { message = "Input rejected" }, command.RootElement.GetProperty("id").GetString());
        await session.ReceiveAsync();

        Assert.Equal("Input rejected", (await Assert.ThrowsAsync<IOException>(() => sending)).Message);
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendAudioAsync([1]));
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendAudioAsync(new byte[4802]));
    }

    [Fact]
    public async Task RtcGrantPrecedesReadinessAndNeverEnablesSocketMicrophone()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await session.ConfigureAsync(new() { Voice = "marin", ClientTransports = ["websocket", "webrtc"] });

        using var configure = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());

        Assert.Equal(2, configure.RootElement.GetProperty("payload").GetProperty("clientCapabilities").GetProperty("transports").GetArrayLength());
        socket.Event("voice.session.media", 1, new { grant = MediaGrant() });

        Assert.Contains("voice.session.media", (await session.ReceiveAsync()).Text);
        Assert.Equal("session", session.SessionId);
        await Assert.ThrowsAsync<IOException>(() => session.SendInputAsync("too early", []));
        await session.SendAudioAsync(new byte[1920]);

        Assert.False(socket.Sent.Reader.TryRead(out _));
        await session.MediaReadyAsync(2);

        Assert.False(socket.Sent.Reader.TryRead(out _));
        await session.MediaReadyAsync(1);

        using var ready = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());

        Assert.Equal("voice.media.ready", ready.RootElement.GetProperty("type").GetString());
        socket.Ready(sequence: 2);

        Assert.Contains("voice.session.ready", (await session.ReceiveAsync()).Text);
        await session.SendAudioAsync(new byte[1920]);

        Assert.False(socket.Sent.Reader.TryRead(out _));
    }

    [Fact]
    public async Task RtcGrantCannotCrossConversationOrUnadvertisedCapability()
    {
        foreach (var transports in new[]
        {
            new[]
            {
                "websocket"
            },
            new[]
            {
                "webrtc"
            }
        }

        )
        {
            using var socket = new Socket();
            await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
            await session.ConfigureAsync(new() { Voice = "marin", ClientTransports = transports });
            socket.Event("voice.session.media", 1, new { grant = MediaGrant() }, conversation: transports[0] == "webrtc" ? "foreign" : "conversation");
            await Assert.ThrowsAsync<InvalidDataException>(() => session.ReceiveAsync());
        }
    }

    private static object MediaGrant() => new
    {
        transport = "webrtc",
        mediaGeneration = 1,
        url = "wss://media.example.test",
        token = "fixture",
        room = "room",
        identity = "caller",
        assistantIdentity = "worker",
        assistantTrack = "assistant",
        microphoneTrack = "microphone"
    };

    [Fact]
    public async Task FragmentedUtf8AndReturnedTextSurviveBufferReuse()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var text = new string('é', 5000) + " 🎙️";
        var json = JsonSerializer.Serialize(new { version = 1, type = "voice.transcript", sessionId = "session", conversationId = "conversation", epoch = 1, generation = 1, sequence = 2, payload = new { text } }, FragmentJsonOptions);
        socket.Fragments(Encoding.UTF8.GetBytes(json), 513);

        var first = await session.ReceiveAsync();

        Assert.Equal(json, first.Text);

        using var parsed = JsonDocument.Parse(first.Text!);

        Assert.Equal(text, parsed.RootElement.GetProperty("payload").GetProperty("text").GetString());
        socket.Event("voice.audio.delta", 3, new { audioSequence = 1, audio = "AAAA" });

        Assert.Contains("voice.audio.delta", (await session.ReceiveAsync()).Text);
        Assert.Equal(json, first.Text);
    }

    [Fact]
    public async Task FragmentedMessageAtTheExistingLimitRemainsValid()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var json = """{"version":1,"type":"voice.transcript","sessionId":"session","epoch":1,"generation":1,"sequence":2,"payload":{}}""";
        var frame = Encoding.UTF8.GetBytes(json.PadRight(524288));
        socket.Fragments(frame, 8192);

        Assert.Equal(frame.Length, Encoding.UTF8.GetByteCount((await session.ReceiveAsync()).Text!));
    }

    [Fact]
    public async Task FragmentedMessageOverTheExistingLimitIsRejected()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);
        socket.Fragments(new byte[524289], 8192);
        await Assert.ThrowsAsync<IOException>(() => session.ReceiveAsync());
    }

    [Fact]
    public async Task CancellationDuringAFragmentedMessageRemainsEffective()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);
        socket.Raw(Encoding.UTF8.GetBytes("""{"version":1,"""), false);

        using var cancel = new CancellationTokenSource();
        var reading = session.ReceiveAsync(cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }

    [Fact]
    public async Task ValidatedEventSurvivesTheReaderAndPreservesExactLegacyText()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var json = "  " + JsonSerializer.Serialize(new { version = 1, type = "voice.audio.delta", sessionId = "session", epoch = 1, generation = 1, sequence = 2, payload = new { audioSequence = 1, audio = "AQIDBA==" } }) + "  ";
        socket.Fragments(Encoding.UTF8.GetBytes(json), 13);

        var first = await session.ReceiveAsync();
        var value = Assert.IsType<JsonElement>(first.LiveEvent);

        Assert.Equal("AQIDBA==", value.GetProperty("payload").GetProperty("audio").GetString());
        socket.Event("voice.audio.delta", 3, new { audioSequence = 2, audio = "AAAA" });
        await session.ReceiveAsync();

        Assert.Equal("AQIDBA==", value.GetProperty("payload").GetProperty("audio").GetString());
        Assert.Equal(json, first.Text);
    }

    [Fact]
    public void DetachedEventDoesNotKeepMutableCallerStorage()
    {
        var bytes = Encoding.UTF8.GetBytes("{\"type\":\"voice.audio.delta\",\"payload\":{\"audio\":\"AQIDBA==\"}}");
        RealtimeVoiceSessionMessage message;
        using (var document = JsonDocument.Parse(bytes))
            message = RealtimeVoiceSessionMessage.FromLiveEvent(document.RootElement, bytes);
        Array.Fill(bytes, (byte)' ');

        Assert.Equal("AQIDBA==", message.LiveEvent!.Value.GetProperty("payload").GetProperty("audio").GetString());
        Assert.Contains("AQIDBA==", message.Text);
        Assert.Null(new RealtimeVoiceSessionMessage { Kind = RealtimeVoiceSessionMessageKind.Text, Text = "legacy" }.LiveEvent);
    }

    private static async Task ReadyAsync(LiveVoiceSession session, Socket socket)
    {
        await session.ConfigureAsync(new() { Voice = "marin" });
        await socket.Sent.Reader.ReadAsync();
        socket.Ready();
        await session.ReceiveAsync();
    }

    [Fact]
    public async Task DisposeCancelsBlockedSendAndDrainsQueuedWritesBeforeClosingSocket()
    {
        using var socket = new Socket();
        var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);
        socket.BlockNextSend = true;
        var active = session.SetOutputMutedAsync(true);
        await socket.SendEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var queued = session.ReportPlaybackAsync(new(1, 0, 0, 0));

        await session.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(WebSocketState.Closed, socket.State);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active.WaitAsync(TimeSpan.FromSeconds(2)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.False(socket.Sent.Reader.TryRead(out _));
    }

    [Fact]
    public async Task QueuedReportCancellationReturnsBeforeActiveWriteAndDoesNotReplay()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);
        socket.BlockNextSend = true;

        var active = session.SetOutputMutedAsync(true);
        await socket.SendEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        using var cancellation = new CancellationTokenSource();
        var queued = session.ReportPlaybackAsync(new(1, 0, 0, 0), cancellation.Token);
        cancellation.Cancel();

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(1)));

            Assert.False(active.IsCompleted);
            Assert.False(socket.Sent.Reader.TryRead(out _));
        }
        finally
        {
            socket.ReleaseSend.TrySetResult();
            await active;
        }

        // The original canceled command remains in the sender's fail-closed path.
        for (var i = 0; i < 100 && socket.State != WebSocketState.Aborted; i++)
            await Task.Delay(10);

        Assert.Equal(WebSocketState.Aborted, socket.State);
        Assert.True(socket.Sent.Reader.TryRead(out _)); // Only the original active control was written.
        Assert.False(socket.Sent.Reader.TryRead(out _));
    }

    [Fact]
    public async Task CaptureQueueAbortBeforeRecoveryMapsDisposedReadToOriginalFailure()
    {
        using var socket = new Socket();
        using var restored = new Socket();
        var initial = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        var diagnostics = new List<Exception>();
        var authorized = 0;
        await using var session = new RecoveringLiveVoiceSession(initial, (id, _) =>
        {
            Assert.Equal("session", id);
            return Task.FromResult<ILiveVoiceSession>(new LiveVoiceSession(restored, "openai:gpt-live-1", "conversation", id));
        }, (_, _) =>
        {
            authorized++;
            return Task.CompletedTask;
        }, delays: [TimeSpan.Zero], diagnostic: (_, error) => diagnostics.Add(error));
        await session.ConfigureAsync(new() { Voice = "marin" });
        socket.Ready();
        await session.ReceiveAsync();

        // Hold the transport writer. Reproduce the interval between reaching the PCM cap
        // and the capture callback notifying the recovery owner about the socket abort.
        socket.BlockNextSend = true;
        var active = initial.SendAudioAsync(new byte[1920]);
        await socket.SendEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var backlog = Enumerable.Range(0, 11).Select(_ => initial.SendAudioAsync(new byte[1920])).ToList();
        var overflow = await Assert.ThrowsAsync<VoiceSendException>(() => initial.SendAudioAsync(new byte[1920]));
        Assert.Equal("queue_capacity", overflow.Reason);
        Assert.Equal(WebSocketState.Aborted, socket.State);

        socket.DisposedRead = true;
        restored.Ready();
        var ready = await session.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains("voice.session.ready", ready.Text);
        Assert.Same(overflow, Assert.Single(diagnostics));
        Assert.Equal(1, authorized);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll(backlog.Append(active)));
        Assert.Equal(3, restored.Sent.Reader.Count); // Configure and two privacy controls, no old PCM.
    }

    [Fact]
    public async Task UnrelatedDisposedReadIsNotRetried()
    {
        using var socket = new Socket();
        var initial = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await using var session = new RecoveringLiveVoiceSession(initial, (_, _) => throw new InvalidOperationException(), (_, _) => Task.CompletedTask, delays: []);
        await session.ConfigureAsync(new() { Voice = "marin" });
        socket.DisposedRead = true;

        await Assert.ThrowsAsync<ObjectDisposedException>(() => session.ReceiveAsync());
    }

    private sealed class Socket : WebSocket
    {
        public bool BlockNextSend;
        public bool DisposedRead;
        public readonly TaskCompletionSource SendEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource ReleaseSend = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly Channel<byte[]> Sent = Channel.CreateUnbounded<byte[]>();
        private readonly Channel<(byte[] Bytes, WebSocketMessageType Type, bool End)> incoming = Channel.CreateUnbounded<(byte[], WebSocketMessageType, bool)>();
        private WebSocketState state = WebSocketState.Open;

        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => state;

        public override string? SubProtocol => null;

        public void Ready(
            string conversation = "conversation",
            string model = "openai:gpt-live-1",
            string voice = "marin",
            int rate = 24000,
            int sequence = 1) => Event("voice.session.ready", sequence, new { voice, model = new { id = model, runtime = "live", protocolVersion = 1, websocketRoute = "/live", audio = new { encoding = "pcm16le", sampleRate = rate, channels = 1 } } }, conversation: conversation);

        public void Event(
            string type,
            int sequence,
            object payload,
            string? commandId = null,
            int epoch = 1,
            string conversation = "conversation") => incoming.Writer.TryWrite((JsonSerializer.SerializeToUtf8Bytes(new { version = 1, type, sessionId = "session", conversationId = conversation, epoch, generation = 1, sequence, commandId, payload }), WebSocketMessageType.Text, true));

        public void Raw(byte[] bytes, bool end) => incoming.Writer.TryWrite((bytes, WebSocketMessageType.Text, end));

        public void Fragments(byte[] bytes, int size)
        {
            for (var offset = 0; offset < bytes.Length; offset += size)
                Raw(bytes.AsSpan(offset, Math.Min(size, bytes.Length - offset)).ToArray(), offset + size >= bytes.Length);
        }

        public void CloseFrame() => incoming.Writer.TryWrite(([], WebSocketMessageType.Close, true));

        public override void Abort()
        {
            state = WebSocketState.Aborted;
            incoming.Writer.TryComplete(new WebSocketException());
        }

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            state = WebSocketState.Closed;

            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose()
        {
            state = WebSocketState.Closed;
            incoming.Writer.TryComplete();
        }

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(DisposedRead, typeof(ClientWebSocket));

            var item = await incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            item.Bytes.AsSpan().CopyTo(buffer.AsSpan());

            return new(item.Bytes.Length, item.Type, item.End);
        }

        public override async Task SendAsync(
            ArraySegment<byte> buffer,
            WebSocketMessageType messageType,
            bool endOfMessage,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (BlockNextSend)
            {
                BlockNextSend = false;
                SendEntered.TrySetResult();
                await ReleaseSend.Task.WaitAsync(cancellationToken);
            }

            Sent.Writer.TryWrite(buffer.ToArray());
        }
    }

    [Fact]
    public async Task ClipboardImageUsesBoundedUploadAndImageOnlySendWaitsForAcknowledgment()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var files = new ImageFiles();
        var data = new ImageData();
        using var draft = new VoiceInputViewModel(data, files, new Clipboard([1, 2, 3]));
        draft.Bind(session, "session", true);
        await draft.PasteCommand.ExecuteAsync(null);

        Assert.Single(draft.Images);
        Assert.Equal(8 * 1024 * 1024, files.Limit);
        Assert.Equal("session", data.UploadedSession);
        Assert.Equal(1, files.Saves);

        var send = draft.SendAsync("", [], []);
        using var command = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());

        Assert.False(send.IsCompleted);
        Assert.Single(draft.Images);
        Assert.Equal("media-one", command.RootElement.GetProperty("payload").GetProperty("imageMediaIds")[0].GetString());
        socket.Event("voice.command.accepted", 2, new { }, command.RootElement.GetProperty("id").GetString());
        await session.ReceiveAsync();
        await send;

        Assert.Empty(draft.Images);
    }

    [Fact]
    public async Task ClipboardEmptyOversizedAndFourImageLimitDoNotUpload()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var clipboard = new Clipboard(null);
        var files = new ImageFiles();
        var data = new ImageData();
        using var draft = new VoiceInputViewModel(data, files, clipboard);
        draft.Bind(session, "session", true);
        await draft.PasteCommand.ExecuteAsync(null);

        Assert.Empty(draft.Images);
        Assert.Equal("", draft.Error);
        clipboard.Bytes = new byte[8 * 1024 * 1024 + 1];
        await draft.PasteCommand.ExecuteAsync(null);

        Assert.Contains("8 MiB", draft.Error);
        Assert.Equal(0, files.Saves);
        Assert.Null(data.UploadedSession);

        for (var i = 0; i < 4; i++)
            draft.Images.Add(new("media-" + i, "image"));

        clipboard.Bytes = [1];
        await draft.PasteCommand.ExecuteAsync(null);

        Assert.Contains("four", draft.Error);
        Assert.Equal(0, files.Saves);
    }

    [Fact]
    public async Task ClipboardResultAfterRebindCannotUploadOrChangeReplacementDraft()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var result = new TaskCompletionSource<byte[]?>();
        var clipboard = new Clipboard(null)
        {
            Wait = result.Task
        };
        var files = new ImageFiles();
        using var draft = new VoiceInputViewModel(new ImageData(), files, clipboard);
        draft.Bind(session, "session", true);

        var paste = draft.PasteCommand.ExecuteAsync(null);
        draft.Bind(session, "session", false);
        draft.Bind(session, "session", true);
        draft.Text = "replacement";
        result.SetResult([1, 2]);
        await paste;

        Assert.Equal(0, files.Saves);
        Assert.Empty(draft.Images);
        Assert.Equal("replacement", draft.Text);
        Assert.False(draft.Busy);
    }

    [Fact]
    public async Task ClipboardUploadFailureRetainsDraftAndLateUploadCannotEnterReplacement()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);

        var upload = new TaskCompletionSource<string>();
        var data = new ImageData
        {
            Wait = upload.Task
        };
        using var draft = new VoiceInputViewModel(data, new ImageFiles(), new Clipboard([1]));
        draft.Bind(session, "session", true);
        draft.Text = "retained";

        var paste = draft.PasteCommand.ExecuteAsync(null);
        upload.SetException(new InvalidOperationException("Upload failed"));
        await paste;

        Assert.Equal("retained", draft.Text);
        Assert.Contains("Upload failed", draft.Error);
        Assert.Empty(draft.Images);
        upload = new();
        data.Wait = upload.Task;
        paste = draft.PasteCommand.ExecuteAsync(null);
        draft.Bind(session, "session", false);
        draft.Bind(session, "session", true);
        draft.Text = "replacement";
        upload.SetResult("obsolete");
        await paste;

        Assert.Empty(draft.Images);
        Assert.Equal("replacement", draft.Text);
        Assert.False(draft.Busy);
    }

    private sealed class Clipboard(byte[]? bytes) : GaiaDesktop.Shared.Services.Common.IWindowsClipboardService
    {
        public byte[]? Bytes = bytes;
        public Task<byte[]?>? Wait;

        public Task<byte[]?> GetImageFromClipboardAsPngAsync() => Wait ?? Task.FromResult(Bytes);

        public Task<byte[]?> GetImageFromClipboardAsync() => throw new NotSupportedException();

        public void CopyToClipboard(string text) => throw new NotSupportedException();

        public void CopyToClipboard(Gaia.Sdk.Contracts.Dto.Chat.ChatMessageDto message) => throw new NotSupportedException();
    }

    private sealed class ImageFiles : IImageFileService
    {
        public int Limit;
        public int Saves;

        public Task<string> ConvertImageToDataUrl(string localUri, int maximumBytes, CancellationToken cancellationToken)
        {
            Limit = maximumBytes;
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult("data:image/png;base64,AAAA");
        }

        public Task<string> ConvertImageToDataUrl(string localUri) => throw new InvalidOperationException("Unbounded image read");

        public Task<IEnumerable<string>> ChooseImagesAsync() => Task.FromResult<IEnumerable<string>>(["fixture.png"]);

        public Task<string> SaveImageToTemporaryAsync(byte[] imageBytes)
        {
            Saves++;

            return Task.FromResult("clipboard.png");
        }
    }

    private sealed class ImageData : IVoiceSessionDataService
    {
        public string? UploadedSession;
        public Task<string>? Wait;

        public Task<string> UploadImageAsync(string sessionId, string dataUrl, CancellationToken cancellationToken = default)
        {
            UploadedSession = sessionId;

            return Wait ?? Task.FromResult("media-one");
        }

        public Task<VoiceRecordingsDto> GetRecordingsAsync(string sessionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task PlayRecordingAsync(string sessionId, string recordingId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void StopReplay() => throw new NotSupportedException();

        public Task PlayRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task ExportRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<RunRecoveryResponseDto> GetTaskAsync(string runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<RunResultResponseDto> GetTaskResultAsync(string runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task DecideApprovalAsync(
            string runId,
            string approvalId,
            bool approved,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task CancelTaskAsync(string runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public string? GetPendingApprovalDecision(string runId) => throw new NotSupportedException();

        public bool TryMarkApprovalDecision(string runId, string approvalId) => throw new NotSupportedException();

        public void ClearApprovalDecision(string runId, string approvalId) => throw new NotSupportedException();
    }
}
