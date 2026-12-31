using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

namespace Gaia.Sdk.Voice;
/// <summary>Replaces a lost provider session from authorized GAIA history. Never retries input or actions.</summary>
internal sealed class RecoveringLiveVoiceSession : IRecoveringLiveVoiceSession
{
    private readonly Func<string?, CancellationToken, Task<ILiveVoiceSession>> connect;
    private readonly Func<string, CancellationToken, Task> authorize;
    private readonly CancellationTokenSource lifetime = new();
    private readonly CancellationToken lifetimeToken;
    private int lifetimeStopped;
    private readonly TimeSpan[] delays;
    private readonly TimeSpan startupTimeout;
    private readonly Action<string, Exception>? diagnostic;
    private readonly TaskCompletionSource configured = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ILiveVoiceSession? physical;
    private RealtimeVoiceConfigureOptions? configuration;
    private string? sessionId;
    private bool ended, closing, ready, microphoneMuted, outputMuted;
    private int attempt;
    private ILiveVoiceSession? mediaRecoveryOwner;
    private readonly bool websocketFallbackEnabled;
    private long configuredAt, readyAt;

    public event Action? Recovering;

    public string? SessionId => sessionId;

    public bool IsOpen => !ended;

    internal RecoveringLiveVoiceSession(
        ILiveVoiceSession initial,
        Func<string?, CancellationToken, Task<ILiveVoiceSession>> connect,
        Func<string, CancellationToken, Task> authorize,
        string? recoverSessionId = null,
        TimeSpan[]? delays = null,
        TimeSpan? startupTimeout = null,
        bool websocketFallbackEnabled = false,
        Action<string, Exception>? diagnostic = null)
    {
        lifetimeToken = lifetime.Token;
        this.websocketFallbackEnabled = websocketFallbackEnabled;
        this.diagnostic = diagnostic;
        physical = initial;
        this.connect = connect;
        this.authorize = authorize;
        sessionId = recoverSessionId;
        this.delays = delays ?? [TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(25)];
        this.startupTimeout = startupTimeout ?? TimeSpan.FromSeconds(25);
    }

    public async Task ConfigureAsync(RealtimeVoiceConfigureOptions options, CancellationToken cancellationToken = default)
    {
        if (configuration != null || ended)
            throw new InvalidOperationException("Voice session is already configured or closed.");

        configuration = options;
        configuredAt = Stopwatch.GetTimestamp();
        var initial = physical!;
        configured.TrySetResult();

        try
        {
            await initial.ConfigureAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (IsTransient(error) && !cancellationToken.IsCancellationRequested)
        {
            diagnostic?.Invoke("configure", error);
            await InterruptAsync(initial).ConfigureAwait(false);
        }
    }

    public async Task<RealtimeVoiceSessionMessage> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        using var receiveLifetime = CancellationTokenSource.CreateLinkedTokenSource(lifetimeToken, cancellationToken);
        await configured.Task.WaitAsync(receiveLifetime.Token).ConfigureAwait(false);

        while (!ended)
        {
            ILiveVoiceSession? reading = null;

            try
            {
                if (physical == null)
                    await ReplaceAsync(receiveLifetime.Token).ConfigureAwait(false);

                if (ended)
                    break;

                using var readDeadline = CancellationTokenSource.CreateLinkedTokenSource(receiveLifetime.Token);

                SetStartupDeadline(readDeadline);

                reading = physical;

                if (reading == null)
                    continue;

                var message = await reading.ReceiveAsync(readDeadline.Token).ConfigureAwait(false);

                if (ended)
                    break;

                if (!ReferenceEquals(physical, reading))
                    continue;

                await ApplyMessageAsync(message, reading, receiveLifetime.Token).ConfigureAwait(false);
                return message;
            }
            catch (Exception error) when (!ended && !receiveLifetime.IsCancellationRequested && IsTransportFailure(error, reading))
            {
                await HandleTransportFailureAsync(error, reading).ConfigureAwait(false);
            }
        }

        return new()
        {
            Kind = RealtimeVoiceSessionMessageKind.Close
        };
    }

    private void SetStartupDeadline(CancellationTokenSource readDeadline)
    {
        if (!ready && !closing)
            readDeadline.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1, (startupTimeout - Stopwatch.GetElapsedTime(configuredAt)).TotalMilliseconds)));
    }

    private async Task ApplyMessageAsync(RealtimeVoiceSessionMessage message, ILiveVoiceSession reading, CancellationToken token)
    {
        if (message.Kind == RealtimeVoiceSessionMessageKind.Close)
            throw new IOException("Voice connection was interrupted.");

        if (message.LiveEvent is { } liveEvent)
            await ApplyStateAsync(liveEvent, reading, token).ConfigureAwait(false);
        else if (message.Text != null)
        {
            using var document = JsonDocument.Parse(message.Text);
            await ApplyStateAsync(document.RootElement, reading, token).ConfigureAwait(false);
        }
    }

    private async Task HandleTransportFailureAsync(Exception error, ILiveVoiceSession? reading)
    {
        if (closing)
        {
            ended = true;
            return;
        }

        var failed = reading ?? physical;
        diagnostic?.Invoke("receive", ReportedFailure(error, failed));
        await InterruptAsync(failed).ConfigureAwait(false);
    }

    private async Task ApplyStateAsync(JsonElement root, ILiveVoiceSession source, CancellationToken cancellationToken)
    {
        switch (root.GetProperty("type").GetString())
        {
            case "voice.session.media":
                if (!closing)
                    sessionId = source.SessionId;
                break;
            case "voice.session.ready":
                if (closing)
                    return;
                sessionId = source.SessionId;
                // Restore privacy controls before presentation can restart capture. Recording always starts off.
                await source.SetMicrophoneMutedAsync(microphoneMuted, cancellationToken).ConfigureAwait(false);
                await source.SetOutputMutedAsync(outputMuted, cancellationToken).ConfigureAwait(false);
                readyAt = Stopwatch.GetTimestamp();
                ready = true;
                break;
            case "voice.session.closed":
                var payload = root.GetProperty("payload");
                if (payload.TryGetProperty("state", out var state) && state.GetString() == "disconnected")
                    throw new IOException("The provider connection was interrupted.");
                ended = true;
                ready = false;
                break;
            case "voice.error":
                ApplyError(root.GetProperty("payload"));
                break;
        }
    }

    private void ApplyError(JsonElement error)
    {
        if (error.TryGetProperty("fatal", out var fatal) && fatal.GetBoolean())
        {
            var code = error.TryGetProperty("code", out var value) ? value.GetString() : null;

            if (code is "live_transport_error" or "voice_session_owned")
                throw new IOException("Voice connection requires replacement.");

            ended = true;
            ready = false;
        }
    }

    public Task RecoverMediaAsync()
    {
        var current = physical;

        if (ended || closing || current == null || Interlocked.CompareExchange(ref mediaRecoveryOwner, current, null) != null)
            return Task.CompletedTask;

        Recovering?.Invoke();
        _ = WaitForControlCloseAsync(current);

        return Task.CompletedTask;
    }

    private async Task WaitForControlCloseAsync(ILiveVoiceSession current)
    {
        try
        {
            // Track removal can precede GAIA's closing event. Keep control receiving within the existing startup deadline.
            await Task.Delay(startupTimeout, lifetimeToken).ConfigureAwait(false);

            if (ended || closing || !ReferenceEquals(physical, current))
                return;

            if (websocketFallbackEnabled && configuration is { } prior)
                configuration = new RealtimeVoiceConfigureOptions
                {
                    ClientTransports = ["websocket"],
                    SupportsSubagents = prior.SupportsSubagents,
                    SupportsAgentTeams = prior.SupportsAgentTeams,
                    UseAudio = prior.UseAudio,
                    Instructions = prior.Instructions,
                    VoiceInstructions = prior.VoiceInstructions,
                    DelegationMode = prior.DelegationMode,
                    Tools = prior.Tools,
                    Voice = prior.Voice,
                    Model = prior.Model
                };

            await InterruptAsync(current).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (lifetimeToken.IsCancellationRequested)
        {
            // Disposal cancels the final control wait.
        }
        catch (Exception error)
        {
            diagnostic?.Invoke("media_recovery", error);
        }
        finally
        {
            Interlocked.CompareExchange(ref mediaRecoveryOwner, null, current);
        }
    }

    private async Task InterruptAsync(ILiveVoiceSession? failed)
    {
        // Capture, playback and receive can all fail on one socket. Only the first failure
        // owns the handoff. A late callback must never clear a newly authorized connection.
        if (failed == null || !ReferenceEquals(Interlocked.CompareExchange(ref physical, null, failed), failed))
            return;

        if (ready && Stopwatch.GetElapsedTime(readyAt) >= TimeSpan.FromSeconds(60))
            attempt = 0;

        ready = false;
        Interlocked.CompareExchange(ref mediaRecoveryOwner, null, failed);

        if (!ended && !closing)
            Recovering?.Invoke();

        await failed.DisposeAsync().ConfigureAwait(false); // Stops upstream input and rejects uncertain commands.
    }

    private async Task ReplaceAsync(CancellationToken cancellationToken)
    {
        if (configuration == null)
            throw new InvalidOperationException("Configure voice before receiving events.");

        if (attempt >= delays.Length)
            throw new InvalidOperationException("Voice reconnect limit reached. Start a new call to try again.");

        await Task.Delay(delays[attempt++], cancellationToken).ConfigureAwait(false);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(startupTimeout);

        if (sessionId != null)
        {
            try
            {
                await authorize(sessionId, deadline.Token).ConfigureAwait(false);
            }
            catch (VoiceSessionClosedException)
            {
                ended = true;
                ready = false;

                return;
            }
        }

        var replacement = await connect(sessionId, deadline.Token).ConfigureAwait(false);

        if (ended || closing || cancellationToken.IsCancellationRequested)
        {
            await replacement.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            return;
        }

        physical = replacement;
        configuredAt = Stopwatch.GetTimestamp();
        await replacement.ConfigureAsync(configuration, deadline.Token).ConfigureAwait(false);
    }

    private bool IsTransportFailure(Exception error, ILiveVoiceSession? source) =>
        IsTransient(error) || error is ObjectDisposedException && source != null
            && (!ReferenceEquals(Volatile.Read(ref physical), source) || source is LiveVoiceSession { SendFailure: not null });

    private static Exception ReportedFailure(Exception error, ILiveVoiceSession? source) =>
        error is ObjectDisposedException && source is LiveVoiceSession { SendFailure: { } failure } ? failure : error;

    private static bool IsTransient(Exception error) => error switch
    {
        InvalidDataException => false,
        GaiaApiException api => api.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Gone) && api.Retryable != false,
        _ => error is IOException or WebSocketException or HttpRequestException or OperationCanceledException or TimeoutException,
    };

    private ILiveVoiceSession Current => !ended && !closing && ready && Volatile.Read(ref mediaRecoveryOwner) == null && physical is { } current ? current : throw new IOException("Voice is reconnecting. Input was not sent.");

    public Task MediaReadyAsync(int mediaGeneration, CancellationToken cancellationToken = default) => !ended && !closing && physical is { } current ? current.MediaReadyAsync(mediaGeneration, cancellationToken) : Task.CompletedTask;

    public Task ReportRtcPlaybackAsync(VoiceRtcPlaybackReport report, CancellationToken cancellationToken = default) => !ended && !closing && ready && physical is { } current ? current.ReportRtcPlaybackAsync(report, cancellationToken) : Task.CompletedTask;

    public Task SendTextAsync(string text, string platform, CancellationToken cancellationToken = default) => Current.SendTextAsync(text, platform, cancellationToken);

    public Task SendVideoFrameAsync(ReadOnlyMemory<byte> jpeg, CancellationToken cancellationToken = default) =>
        Current.SendVideoFrameAsync(jpeg, cancellationToken);

    public Task SendVideoAccessUnitAsync(ReadOnlyMemory<byte> h264, CancellationToken cancellationToken = default) =>
        Current.SendVideoAccessUnitAsync(h264, cancellationToken);

    public Task SendInputAsync(string text, IReadOnlyList<string> imageMediaIds, CancellationToken cancellationToken = default) => Current.SendInputAsync(text, imageMediaIds, cancellationToken);

    public async Task SendAudioAsync(byte[] audio, CancellationToken cancellationToken = default)
    {
        var current = physical;

        if (!ready || ended || closing || Volatile.Read(ref mediaRecoveryOwner) != null || current == null)
            return;

        try
        {
            await current.SendAudioAsync(audio, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (IsTransportFailure(error, current) && !cancellationToken.IsCancellationRequested)
        {
            if (ReferenceEquals(physical, current))
            {
                diagnostic?.Invoke("capture_send", ReportedFailure(error, current));
                await InterruptAsync(current).ConfigureAwait(false);
            }
        }
    }

    public Task SetMicrophoneMutedAsync(bool muted, CancellationToken cancellationToken = default)
    {
        microphoneMuted = muted;

        return Current.SetMicrophoneMutedAsync(muted, cancellationToken);
    }

    public Task SetOutputMutedAsync(bool muted, CancellationToken cancellationToken = default)
    {
        outputMuted = muted;

        return Current.SetOutputMutedAsync(muted, cancellationToken);
    }

    public Task SetRecordingAsync(bool enabled, CancellationToken cancellationToken = default) => Current.SetRecordingAsync(enabled, cancellationToken);

    public async Task ReportPlaybackAsync(VoicePlaybackReport report, CancellationToken cancellationToken = default)
    {
        var current = physical;

        if (!ready || ended || closing || Volatile.Read(ref mediaRecoveryOwner) != null || current == null)
            return;

        try
        {
            await current.ReportPlaybackAsync(report, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (IsTransportFailure(error, current) && !cancellationToken.IsCancellationRequested)
        {
            if (ReferenceEquals(physical, current))
            {
                diagnostic?.Invoke("playback_report", ReportedFailure(error, current));
                await InterruptAsync(current).ConfigureAwait(false);
            }
        }
    }

    public Task SendToolApprovalDecisionAsync(string approvalRequestId, string decision, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Live approvals use the canonical GAIA Run approval endpoint.");

    public Task SendPlaybackCompletedAsync(string continuationId, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task CloseAsync(string reason, CancellationToken cancellationToken = default)
    {
        if (ended || closing)
            return;

        closing = true;

        var current = physical;

        // A ready session still needs to receive final usage and close events.
        if (!ready)
            StopLifetime();

        ready = false;

        try
        {
            if (current != null)
                await current.CloseAsync(reason, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ended = true;
            StopLifetime();
        }
    }

    public async ValueTask DisposeAsync()
    {
        ended = true;
        ready = false;
        StopLifetime();

        var current = Interlocked.Exchange(ref physical, null);

        if (current != null)
            await current.DisposeAsync().ConfigureAwait(false);
    }

    private void StopLifetime()
    {
        // Close and disposal can overlap. Only the caller running the cancellation callbacks
        // can release their source. Signal pending reads and reconnects before transport teardown.
        if (Interlocked.Exchange(ref lifetimeStopped, 1) != 0)
            return;

        try
        {
            lifetime.Cancel();
        }
        finally
        {
            lifetime.Dispose();
        }
    }
}

internal sealed class VoiceSessionClosedException() : Exception("This voice call has ended. Start a new call to continue.");
