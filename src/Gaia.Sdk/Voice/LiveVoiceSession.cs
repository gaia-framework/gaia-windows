using System.Buffers;
using Gaia.Sdk.Core;
using Gaia.Sdk.Authentication;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Collections.Concurrent;

namespace Gaia.Sdk.Voice;

internal sealed class VoiceSendException(string reason, long queuedBytes, double ageMilliseconds = 0) : IOException("Voice transport could not keep up."), IVoiceFailureMetrics
{
    public string Reason { get; } = reason;

    public long QueuedBytes { get; } = queuedBytes;

    public double AgeMilliseconds { get; } = ageMilliseconds;

    long? IVoiceFailureMetrics.QueuedBytes => QueuedBytes;

    double? IVoiceFailureMetrics.AgeMilliseconds => AgeMilliseconds;
}

/// <summary>GAIA Live v1. One bounded sender owns the socket; capture and UI never run on its receive loop.</summary>
internal sealed class LiveVoiceSession : ILiveVoiceSession
{
    private const string EpochKey = "epoch";
    private const string GenerationKey = "generation";
    private const string ReadyEvent = "voice.session.ready";
    private const string SessionIdKey = "sessionId";

    private sealed record Write(
        byte[] Bytes,
        bool Audio,
        long CaptureGeneration,
        long Created,
        TaskCompletionSource Completion,
        CancellationToken Cancellation,
        bool Video = false,
        bool Streaming = false);

    private readonly WebSocket _socket;
    private readonly WebSocketRenewalClient? _authorization;
    private readonly string _modelId, _conversationId;
    private readonly string? _recoverSessionId;
    private readonly Channel<Write> _writes = Channel.CreateBounded<Write>(new BoundedChannelOptions(32) { SingleReader = true });
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _sender;
    private readonly long _started = Stopwatch.GetTimestamp();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _pending = new();
    private readonly TimeSpan _acknowledgmentTimeout;
    private string? _voice;
    private long _queuedBytes, _captureGeneration, _sampleOffset, _eventSequence;
    private uint _audioSequence;
    private int _epoch, _generation;
    private int _pendingCount;
    private bool _configured, _closing, _closeRequested, _microphoneMuted, _established, _rtcSupported;
    private int _mediaGeneration;
    private bool _acceptsVideo;
    private bool _acceptsText = true;
    private int _videoPending;
    private long _lastVideoSent;
    private int _videoStreamFps;
    private int _videoSequence = -1;
    private int _needsKeyFrame = 1;
    private long _lastVideoTimestamp = -1;
    private long _nextVideoFrame;
    private VoiceSendException? _sendFailure;

    // ClientWebSocket.Abort can dispose the socket before the failing sender hands off to recovery.
    internal VoiceSendException? SendFailure => Volatile.Read(ref _sendFailure);

    public string? SessionId { get; private set; }

    public bool IsOpen => _socket.State == WebSocketState.Open;

    public LiveVoiceSession(
        WebSocket socket,
        string modelId,
        string conversationId,
        string? recoverSessionId,
        TimeSpan? acknowledgmentTimeout = null,
        WebSocketRenewalFactory? renewal = null,
        string? upgradedToken = null,
        long authorizationGeneration = 0)
    {
        _socket = socket;
        _modelId = modelId;
        _conversationId = conversationId;
        _recoverSessionId = recoverSessionId;
        _acknowledgmentTimeout = acknowledgmentTimeout ?? TimeSpan.FromSeconds(10);
        _sender = SendLoopAsync();
        _authorization = renewal?.Create(JsonAsync, _socket.Abort, upgradedToken, authorizationGeneration);
    }

    public Task ConfigureAsync(RealtimeVoiceConfigureOptions options, CancellationToken cancellationToken = default)
    {
        if (_configured)
            throw new InvalidOperationException("Voice connection is already configured.");

        if (options.ClientTransports.Length == 0 || options.ClientTransports.Any(value => value is not ("websocket" or "webrtc")))
            throw new ArgumentException("Unsupported voice client transports.", nameof(options));

        if (options.DelegationMode is not (null or "client" or "responses"))
            throw new ArgumentException("Unsupported voice delegation mode.", nameof(options));

        _configured = true;
        _voice = options.Voice;
        _rtcSupported = options.ClientTransports.Contains("webrtc");
        var capabilities = new Dictionary<string, object> { ["transports"] = options.ClientTransports };
        if (options.SupportsSubagents) capabilities["subagents"] = true;
        if (options.SupportsSubagents && options.SupportsAgentTeams) capabilities["agentTeams"] = true;

        return JsonAsync(new { version = 1, id = "configure", type = "voice.session.configure", payload = new { conversationId = _conversationId, modelId = _modelId, voice = options.Voice, delegationMode = _recoverSessionId == null ? options.DelegationMode : null, recoverSessionId = _recoverSessionId, tools = _recoverSessionId == null ? options.Tools : null, voiceInstructions = _recoverSessionId == null ? options.VoiceInstructions : null, clientCapabilities = capabilities } }, cancellationToken);
    }

    private Task CommandAsync(string type, object payload, CancellationToken cancellationToken = default) => CommandWithIdAsync(type, payload, Guid.NewGuid().ToString("N"), cancellationToken);

    private Task CommandWithIdAsync(
        string type,
        object payload,
        string id,
        CancellationToken cancellationToken)
    {
        if (SessionId == null || _closing || !IsOpen)
            throw new IOException("Voice session is not ready.");

        return JsonAsync(new { version = 1, id, type, sessionId = SessionId, epoch = _epoch, generation = _generation, payload }, cancellationToken);
    }

    public Task SetMicrophoneMutedAsync(bool muted, CancellationToken cancellationToken = default)
    {
        _microphoneMuted = muted;
        Interlocked.Increment(ref _captureGeneration);

        return CommandAsync("voice.microphone.mute", new { muted }, cancellationToken);
    }

    public Task SetOutputMutedAsync(bool muted, CancellationToken cancellationToken = default) => CommandAsync("voice.output.control", new { muted, clear = true }, cancellationToken);

    public Task SetRecordingAsync(bool enabled, CancellationToken cancellationToken = default) => CommandAsync("voice.recording.set", new { enabled }, cancellationToken);

    public Task ReportPlaybackAsync(VoicePlaybackReport report, CancellationToken cancellationToken = default) => CommandAsync("voice.playback.report", report, cancellationToken);

    public Task MediaReadyAsync(int mediaGeneration, CancellationToken cancellationToken = default) => !_closing && mediaGeneration > 0 && mediaGeneration == _mediaGeneration ? CommandAsync("voice.media.ready", new { mediaGeneration }, cancellationToken) : Task.CompletedTask;

    public Task ReportRtcPlaybackAsync(VoiceRtcPlaybackReport report, CancellationToken cancellationToken = default) => _established && report.MediaGeneration == _mediaGeneration ? CommandAsync("voice.media.report", report, cancellationToken) : Task.CompletedTask;

    public Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default) => SendInputAsync(text, [], cancellationToken);

    public async Task SendInputAsync(string text, IReadOnlyList<string> imageMediaIds, CancellationToken cancellationToken = default)
    {
        if (!_established)
            throw new IOException("Voice input is not ready.");

        if (!_acceptsText)
            throw new NotSupportedException("This call accepts spoken input only.");

        if (string.IsNullOrWhiteSpace(text) && imageMediaIds.Count == 0)
            throw new ArgumentException("Voice input cannot be empty.", nameof(text));

        if (Interlocked.Increment(ref _pendingCount) > 16)
        {
            Interlocked.Decrement(ref _pendingCount);
            throw new IOException("Too many voice inputs await confirmation.");
        }

        var id = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;

        try
        {
            if (imageMediaIds.Count > 4)
                throw new ArgumentException("Attach up to four images.", nameof(imageMediaIds));

            await CommandWithIdAsync("voice.input.text", new { text, imageMediaIds }, id, cancellationToken);
            await completion.Task.WaitAsync(_acknowledgmentTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new IOException("Voice input delivery was not confirmed. Review conversation history before sending again.");
        }
        finally
        {
            _pending.TryRemove(id, out _);
            Interlocked.Decrement(ref _pendingCount);

            if (completion.Task.IsFaulted)
                _ = completion.Task.Exception;
        }
    }

    public Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Live approvals use the canonical GAIA Run approval endpoint.");

    public Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default) => Task.CompletedTask;

    private void EnsureVideoAllowed(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!_established || SessionId == null || _closing || _closeRequested || !IsOpen)
            throw new IOException("Voice input is not ready.");

        if (!_acceptsVideo)
            throw new NotSupportedException("This call does not accept camera frames.");
    }

    public Task SendVideoFrameAsync(ReadOnlyMemory<byte> jpeg, CancellationToken cancellationToken = default)
    {
        EnsureVideoAllowed(cancellationToken);
        if (VoiceModelDto.RequiresH264(_modelId, _videoStreamFps))
            throw new NotSupportedException("This call requires an H.264 stream.");

        if (jpeg.Length is < 5 or > 131_072 || jpeg.Span[0] != 0xff || jpeg.Span[1] != 0xd8 || jpeg.Span[2] != 0xff
            || jpeg.Span[^2] != 0xff || jpeg.Span[^1] != 0xd9)
            throw new ArgumentException("Use a JPEG up to 128 KiB.", nameof(jpeg));

        // A frame can never displace queued speech or use the control command byte allowance.
        var last = Interlocked.Read(ref _lastVideoSent);

        if (Interlocked.Read(ref _queuedBytes) != 0 || (last != 0 && Stopwatch.GetElapsedTime(last) < TimeSpan.FromSeconds(1)))
            return Task.CompletedTask;

        return OfferVideoAsync(new { jpeg }, streaming: false, cancellationToken);
    }

    public Task SendVideoAccessUnitAsync(ReadOnlyMemory<byte> h264, CancellationToken cancellationToken = default)
    {
        EnsureVideoAllowed(cancellationToken);
        if (_videoStreamFps <= 0)
            throw new NotSupportedException("This call does not accept H.264.");

        // Sequence numbers count all encoded frames, including those discarded by backpressure.
        var sequence = Interlocked.Increment(ref _videoSequence);
        if (h264.Length > 131_072 || Interlocked.Read(ref _queuedBytes) > 4096)
            return DropVideo(streaming: true);

        var key = InspectVideoUnit(h264.Span);
        if (key == null)
        {
            Volatile.Write(ref _needsKeyFrame, 1);
            throw new ArgumentException("Expected Annex B video with SPS and PPS on every IDR.", nameof(h264));
        }

        if (!key.Value && Volatile.Read(ref _needsKeyFrame) != 0)
            return Task.CompletedTask;

        // Allow short scheduling jitter like the other clients, without sending a burst after a stall.
        var now = Stopwatch.GetTimestamp();
        var interval = Stopwatch.Frequency / _videoStreamFps;
        var next = Interlocked.Read(ref _nextVideoFrame);
        var timestampMs = (long)Stopwatch.GetElapsedTime(_started, now).TotalMilliseconds;
        if (next - now > 3 * interval || timestampMs <= Interlocked.Read(ref _lastVideoTimestamp))
            return DropVideo(streaming: true);

        Interlocked.Exchange(ref _nextVideoFrame, Math.Max(next, now) + interval);
        Interlocked.Exchange(ref _lastVideoTimestamp, timestampMs);
        return OfferVideoAsync(new { h264, timestampMs, sequence }, streaming: true, cancellationToken);
    }

    private static bool? InspectVideoUnit(ReadOnlySpan<byte> h264)
    {
        var sps = false;
        var pps = false;

        ReadOnlySpan<byte> prefix = [0, 0, 1];
        var start = h264.IndexOf(prefix);
        if (start != 0 && (start != 1 || h264[0] != 0))
            return null;

        while ((start = h264.IndexOf(prefix)) >= 0 && start + 3 < h264.Length)
        {
            h264 = h264[(start + 3)..];
            switch (h264[0] & 31)
            {
                case 7:
                    sps = true;
                    break;
                case 8:
                    pps = true;
                    break;
                case 1:
                    return false;
                case 5 when sps && pps:
                    return true;
                case 5:
                    return null;
            }
        }

        return null;
    }

    private Task DropVideo(bool streaming)
    {
        if (streaming)
            Volatile.Write(ref _needsKeyFrame, 1);

        return Task.CompletedTask;
    }

    private Task OfferVideoAsync<T>(T payload, bool streaming, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1,
            id = Guid.NewGuid().ToString("N"),
            type = "voice.input.video",
            sessionId = SessionId,
            epoch = _epoch,
            generation = _generation,
            payload
        }, GaiaJson.Options);

        if (Interlocked.CompareExchange(ref _videoPending, 1, 0) != 0)
            return DropVideo(streaming);

        if (streaming)
            Volatile.Write(ref _needsKeyFrame, 0);

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        if (_writes.Writer.TryWrite(new(bytes, false, 0, Stopwatch.GetTimestamp(), completion, cancellationToken, Video: true, Streaming: streaming)))
            return AwaitWriteAsync(completion.Task, cancellationToken);

        Volatile.Write(ref _videoPending, 0);
        return DropVideo(streaming);
    }

    public async Task SendAudioAsync(byte[] audio, CancellationToken cancellationToken = default)
    {
        if (!_established || SessionId == null || _closing || _mediaGeneration > 0)
            return;

        if (audio.Length == 0 || audio.Length > 4800 || audio.Length % 2 != 0)
            throw new ArgumentException("PCM requires 1–2400 complete samples.", nameof(audio));

        for (var offset = 0; offset < audio.Length; offset += 1920)
            await EnqueueAsync(audio.AsSpan(offset, Math.Min(1920, audio.Length - offset)).ToArray(), true, cancellationToken);
    }

    private Task JsonAsync(object value, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, GaiaJson.Options);

        if (bytes.Length > 16384)
            throw new ArgumentException("Voice command exceeds the connection limit.");

        return EnqueueAsync(bytes, false, cancellationToken);
    }

    private Task EnqueueAsync(byte[] bytes, bool audio, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = Interlocked.Add(ref _queuedBytes, bytes.Length);

        if (count > 24000 || !_writes.Writer.TryWrite(new(bytes, audio, Interlocked.Read(ref _captureGeneration), Stopwatch.GetTimestamp(), completion, cancellationToken)))
        {
            Interlocked.Add(ref _queuedBytes, -bytes.Length);
            var failure = new VoiceSendException("queue_capacity", count);
            Interlocked.CompareExchange(ref _sendFailure, failure, null);
            _socket.Abort();
            throw failure;
        }

        return AwaitWriteAsync(completion.Task, cancellationToken);
    }

    private static async Task AwaitWriteAsync(Task completion, CancellationToken cancellationToken)
    {
        try
        {
            await completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The write stays owned by the sender: cancellation still aborts/drains it,
            // and no uncertain command is removed, retried or replayed here.
            _ = completion.ContinueWith(static task =>
            {
                _ = task.Exception;
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    private async Task SendLoopAsync()
    {
        Exception? failure = null;

        try
        {
            // Socket writes must keep moving when the call UI is busy or minimized.
            await foreach (var write in _writes.Reader.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
            {
                await SendWriteAsync(write).ConfigureAwait(false);
            }
        }
        catch (Exception error)
        {
            failure = error;
            if (error is VoiceSendException sendFailure)
                Interlocked.CompareExchange(ref _sendFailure, sendFailure, null);

            _socket.Abort();
        }
        finally
        {
            RejectPending();
            _writes.Writer.TryComplete(failure);

            while (_writes.Reader.TryRead(out var pending))
            {
                if (!pending.Video)
                    Interlocked.Add(ref _queuedBytes, -pending.Bytes.Length);
                pending.Completion.TrySetException(failure ?? new IOException("Voice connection closed."));
            }
        }
    }

    private async ValueTask SendWriteAsync(Write write)
    {
        try
        {
            if (write.Video && SkipVideo(write))
            {
                if (write.Streaming)
                    Volatile.Write(ref _needsKeyFrame, 1);

                write.Completion.TrySetResult();
                return;
            }

            // Cancelling a WebSocket send in progress would tear down the whole audio call.
            var sendToken = write.Video ? CancellationToken.None : write.Cancellation;
            sendToken.ThrowIfCancellationRequested();

            var bytes = write.Audio ? EncodeAudio(write) : write.Bytes;

            using var writeLifetime = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, sendToken);
            writeLifetime.CancelAfter(TimeSpan.FromSeconds(5));

            if (write.Video && !write.Streaming)
                Interlocked.Exchange(ref _lastVideoSent, Stopwatch.GetTimestamp());

            await _socket.SendAsync(bytes, write.Audio ? WebSocketMessageType.Binary : WebSocketMessageType.Text, true, writeLifetime.Token).ConfigureAwait(false);
            write.Completion.TrySetResult();
        }
        catch (Exception error)
        {
            write.Completion.TrySetException(error);
            throw;
        }
        finally
        {
            if (write.Video)
                Volatile.Write(ref _videoPending, 0);
            else
                Interlocked.Add(ref _queuedBytes, -write.Bytes.Length);
        }
    }

    private byte[] EncodeAudio(Write write)
    {
        var bytes = write.Bytes;
        var ageMilliseconds = Stopwatch.GetElapsedTime(write.Created).TotalMilliseconds;

        if (ageMilliseconds > 200)
            throw new VoiceSendException("stale_audio", Interlocked.Read(ref _queuedBytes), ageMilliseconds);

        if (_microphoneMuted || write.CaptureGeneration != Interlocked.Read(ref _captureGeneration))
            bytes = new byte[bytes.Length];

        bytes = VoiceAudioFrame.Encode(_audioSequence++, _sampleOffset, Stopwatch.GetElapsedTime(_started, write.Created).TotalMilliseconds, bytes);
        _sampleOffset += write.Bytes.Length / 2;
        return bytes;
    }

    private bool SkipVideo(Write write)
    {
        var last = Interlocked.Read(ref _lastVideoSent);

        return write.Cancellation.IsCancellationRequested || _closeRequested || _closing
            || Stopwatch.GetElapsedTime(write.Created).TotalMilliseconds > 200
            || (!write.Streaming && last != 0 && Stopwatch.GetElapsedTime(last) < TimeSpan.FromSeconds(1));
    }

    public async Task<RealtimeVoiceSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await ReadMessageAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            RejectPending();
            throw;
        }
    }

    private async Task<RealtimeVoiceSessionMessage> ReadMessageAsync(CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(8192);

        try
        {
            while (true)
            {
                using var message = new MemoryStream();
                if (!await ReadFrameAsync(buffer, message, cancellationToken).ConfigureAwait(false))
                {
                    MarkClosed();
                    return new() { Kind = RealtimeVoiceSessionMessageKind.Close };
                }

                using var document = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
                var root = document.RootElement;

                if (!AcceptEvent(root))
                    continue;

                return RealtimeVoiceSessionMessage.FromLiveEvent(root, message.GetBuffer().AsSpan(0, (int)message.Length));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private async ValueTask<bool> ReadFrameAsync(byte[] buffer, MemoryStream message, CancellationToken cancellationToken)
    {
        WebSocketReceiveResult result;
        do
        {
            result = await _socket.ReceiveAsync(buffer, cancellationToken).ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
                return false;

            if (result.MessageType != WebSocketMessageType.Text || message.Length + result.Count > 524288)
                throw new IOException("Invalid Live event frame.");

            message.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return true;
    }

    private bool AcceptEvent(JsonElement root)
    {
        if (_authorization?.Consume(root) == true)
            return false;

        if (root.GetProperty("version").GetInt32() != 1)
            return false;

        var type = root.GetProperty("type").GetString();

        if (!EligibleBeforeHandshake(root, type))
            return false;

        if (!ApplyHandshake(root, type))
            return false;

        if (!MatchesIdentity(root))
            return false;

        if (!AdvanceSequence(root))
            return false;

        if (_closing && type is "voice.audio.delta" or ReadyEvent)
            return false;

        SettleCommand(root, type);

        // Settle command outcomes above, but do not surface shutdown warnings after local End Call.
        if (_closeRequested && type == "voice.error")
            return false;

        if (type == "voice.session.closed")
            MarkClosed();

        return true;
    }

    private bool EligibleBeforeHandshake(JsonElement root, string? type)
    {
        if (_closing && type is ReadyEvent or "voice.session.media" or "voice.session.media.state" or "voice.audio.delta")
            return false;

        if (SessionId == null && type is not (ReadyEvent or "voice.session.media" or "voice.error"))
            return false;

        if (!MatchesIdentity(root))
            return false;

        if (root.TryGetProperty("sequence", out var receivedSequence) && receivedSequence.GetInt64() <= _eventSequence)
            return false;

        return true;
    }

    private bool MatchesIdentity(JsonElement root) =>
        SessionId == null || root.GetProperty(SessionIdKey).GetString() == SessionId
            && root.GetProperty(EpochKey).GetInt32() == _epoch && root.GetProperty(GenerationKey).GetInt32() == _generation;

    private bool ApplyHandshake(JsonElement root, string? type)
    {
        if (type == "voice.session.media")
        {
            var grant = ValidateMediaGrant(root);

            if (grant.MediaGeneration <= _mediaGeneration)
                return false;

            SetIdentity(root);
            _mediaGeneration = grant.MediaGeneration;
        }

        if (type == ReadyEvent)
        {
            if (_closing || _established)
                return false;

            ValidateReady(root);
            SetIdentity(root);
            _established = true;
        }

        return true;
    }

    private bool AdvanceSequence(JsonElement root)
    {
        if (root.TryGetProperty("sequence", out var sequence))
        {
            if (sequence.GetInt64() <= _eventSequence)
                return false;

            _eventSequence = sequence.GetInt64();
        }

        return true;
    }

    private void SettleCommand(JsonElement root, string? type)
    {
        if (SessionId != null && root.TryGetProperty("commandId", out var commandId) && commandId.ValueKind == JsonValueKind.String && _pending.TryGetValue(commandId.GetString()!, out var pending))
        {
            if (type == "voice.command.accepted")
                pending.TrySetResult();
            else if (type == "voice.error")
                pending.TrySetException(new IOException(root.GetProperty("payload").GetProperty("message").GetString() ?? "Voice input was rejected."));
        }
    }

    private void MarkClosed()
    {
        _closing = true;
        RejectPending();
        _closed.TrySetResult();
    }

    private void SetIdentity(JsonElement root)
    {
        SessionId = root.GetProperty(SessionIdKey).GetString();
        _epoch = root.GetProperty(EpochKey).GetInt32();
        _generation = root.GetProperty(GenerationKey).GetInt32();
    }

    private VoiceMediaGrantDto ValidateMediaGrant(JsonElement root)
    {
        var grant = root.GetProperty("payload").GetProperty("grant").Deserialize<VoiceMediaGrantDto>(GaiaJson.Options);

        if (!_configured || !_rtcSupported || grant == null || grant.Transport != "webrtc" || grant.MediaGeneration < 1 || root.GetProperty("conversationId").GetString() != _conversationId || string.IsNullOrWhiteSpace(root.GetProperty(SessionIdKey).GetString()) || (_recoverSessionId != null && root.GetProperty(SessionIdKey).GetString() != _recoverSessionId) || root.GetProperty(EpochKey).GetInt32() < 1 || root.GetProperty(GenerationKey).GetInt32() < 1 || !Uri.TryCreate(grant.Url, UriKind.Absolute, out var url) || url.Scheme is not ("ws" or "wss") || !string.IsNullOrEmpty(url.UserInfo) || !string.IsNullOrEmpty(url.Fragment) || new[]
        {
            grant.Token,
            grant.Room,
            grant.Identity,
            grant.AssistantIdentity,
            grant.AssistantTrack,
            grant.MicrophoneTrack
        }.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Invalid voice media grant.");

        return grant;
    }

    private void ValidateReady(JsonElement root)
    {
        var payload = root.GetProperty("payload");
        var model = payload.GetProperty("model");
        var audio = model.GetProperty("audio");

        if (!_configured || root.GetProperty("conversationId").GetString() != _conversationId || string.IsNullOrWhiteSpace(root.GetProperty(SessionIdKey).GetString()) || (_recoverSessionId != null && root.GetProperty(SessionIdKey).GetString() != _recoverSessionId) || root.GetProperty(EpochKey).GetInt32() < 1 || root.GetProperty(GenerationKey).GetInt32() < 1 || model.GetProperty("id").GetString() != _modelId || model.GetProperty("runtime").GetString() != "live" || model.GetProperty("protocolVersion").GetInt32() != 1 || model.GetProperty("websocketRoute").GetString() != "/live" || audio.GetProperty("encoding").GetString() != "pcm16le" || audio.GetProperty("sampleRate").GetInt32() != 24000 || audio.GetProperty("channels").GetInt32() != 1 || (_voice != null && payload.GetProperty("voice").GetString() != _voice))
            throw new InvalidDataException("The effective voice session configuration is incompatible.");

        if (model.TryGetProperty("capabilities", out var capabilities) && capabilities.ValueKind == JsonValueKind.Object)
        {
            _acceptsVideo = capabilities.TryGetProperty("continuousVideo", out var video) && video.ValueKind == JsonValueKind.True;
            _videoStreamFps = capabilities.TryGetProperty("videoStreamFps", out var rate) && rate.ValueKind == JsonValueKind.Number
                && rate.TryGetInt32(out var fps) && fps is > 0 and <= 60 ? fps : 0;
            _acceptsText = !capabilities.TryGetProperty("textContext", out var text) || text.ValueKind != JsonValueKind.False;
        }
    }

    private void RejectPending()
    {
        foreach (var pending in _pending.Values)
            pending.TrySetException(new IOException("Voice input delivery was not confirmed before disconnect."));
    }

    public async Task CloseAsync(string reason, CancellationToken cancellationToken = default)
    {
        if (_closing || _closeRequested)
            return;

        _closeRequested = true;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));

        try
        {
            if (SessionId != null && IsOpen)
                await CommandAsync("voice.session.close", new { }, deadline.Token);

            _closing = true;
            await _closed.Task.WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            // A close acknowledgement is optional once the shutdown deadline expires.
        }
        finally
        {
            _closing = true;
            RejectPending();
            _writes.Writer.TryComplete();

            if (_socket.State == WebSocketState.Open)
            {
                using var closeDeadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

                try
                {
                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, reason, closeDeadline.Token);
                }
                catch (Exception error) when (error is OperationCanceledException or WebSocketException)
                {
                    _socket.Abort();
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _authorization?.Dispose();
        _closing = true;
        RejectPending();
        _writes.Writer.TryComplete();
        await _lifetime.CancelAsync().ConfigureAwait(false);
        await _sender.ConfigureAwait(false);
        _socket.Dispose();
        _lifetime.Dispose();
    }
}
