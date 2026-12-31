using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Gaia.Sdk.Authentication;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Services.Audio;

namespace GaiaDesktop.Services.Audio;

/// <summary>A single microphone session, owned by the open Speech page.</summary>
public sealed class LiveSpeechSession(IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens,
    WebSocketRenewalFactory renewal, IAudioCommunicationsCapture capture) : IDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly SemaphoreSlim _send = new(1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Channel<byte[]> _audio = Channel.CreateBounded<byte[]>(32);
    private bool _translation;
    private Exception? _captureError;
    private int _stopping;
    private int _configurationSent;

    public async Task RunAsync(bool translation, string model, string turnDetection, string language,
        Action<JsonElement> report, CancellationToken token)
    {
        _translation = translation;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        var ct = cancellation.Token;
        var target = BuildWebSocketUri(endpoint.ApiBaseUrl, translation);
        var generation = renewal.Generation;
        var access = tokens.GetAccessToken();
        if (string.IsNullOrEmpty(access)) throw new InvalidOperationException("Sign in before starting speech.");
        _socket.Options.SetRequestHeader("Authorization", $"Bearer {access}");
        using var authorization = renewal.Create(SendJsonAsync, _socket.Abort, access, generation);
        try
        {
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connect.CancelAfter(TimeSpan.FromSeconds(25));
            await _socket.ConnectAsync(target, connect.Token);
            object command = translation
                ? new { type = "realtime.translation.configure", payload = new { targetLanguage = language } }
                : new { type = "transcription.configure", config = new { model, turnDetection } };
            await SendJsonAsync(command, ct);
            Volatile.Write(ref _configurationSent, 1);
        }
        catch (OperationCanceledException) when (Volatile.Read(ref _stopping) != 0
            && _lifetime.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return;
        }
        capture.AudioCaptured += Enqueue;
        capture.Failed += Fail;
        var sender = PumpAudioAsync(ct);
        using var configurationDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        configurationDeadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await ReceiveSpeechAsync(authorization, report, ct, configurationDeadline.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && configurationDeadline.IsCancellationRequested)
        {
            throw new TimeoutException("The speech provider did not finish configuring the microphone session.");
        }
        catch (OperationCanceledException) when (_captureError != null) { throw new IOException("Microphone streaming stopped.", _captureError); }
        catch (OperationCanceledException) when (Volatile.Read(ref _stopping) != 0 && translation)
        {
            // Stopping translation cancels the pending receive.
        }
        finally
        {
            capture.AudioCaptured -= Enqueue;
            capture.Failed -= Fail;
            capture.Stop();
            _audio.Writer.TryComplete();
            await cancellation.CancelAsync();
            await sender;
        }
    }

    private async Task ReceiveSpeechAsync(WebSocketRenewalClient authorization, Action<JsonElement> report,
        CancellationToken ct, CancellationToken deadline)
    {
        var started = false;
        var buffer = new byte[8192];
        using var frame = new MemoryStream();
        while (!ct.IsCancellationRequested)
        {
            var part = await _socket.ReceiveAsync(buffer.AsMemory(), started ? ct : deadline);
            if (!AppendFrame(frame, buffer, part))
                continue;
            using var json = JsonDocument.Parse(frame.GetBuffer().AsMemory(0, (int)frame.Length));
            frame.SetLength(0);
            var item = json.RootElement;
            if (authorization.Consume(item)) continue;
            var type = SpeechEventType(item);
            if (type == "transcription.stopped") return;
            if (type is "transcription.configured" or "realtime.translation.configured" && !started && Volatile.Read(ref _stopping) == 0)
            {
                started = true;
                await capture.StartAsync();
                ct.ThrowIfCancellationRequested();
            }
            report(item);
        }
    }

    private static bool AppendFrame(MemoryStream frame, byte[] buffer, ValueWebSocketReceiveResult part)
    {
        if (part.MessageType == WebSocketMessageType.Close)
            throw new IOException("Speech connection closed.");
        if (part.MessageType != WebSocketMessageType.Text)
            return false;
        if (frame.Length + part.Count > 1024 * 1024)
            throw new IOException("Speech event exceeded the supported size.");

        frame.Write(buffer, 0, part.Count);
        return part.EndOfMessage;
    }

    private static string? SpeechEventType(JsonElement item)
    {
        var type = item.GetProperty("type").GetString();
        if (type is "error" or "transcription.failure")
            throw new InvalidOperationException(item.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                ? message.GetString() : "The speech provider could not complete this session.");
        return type;
    }

    internal static Uri BuildWebSocketUri(string apiBaseUrl, bool translation)
    {
        var api = new Uri(apiBaseUrl);
        if (api.Scheme != "https" && !(api.IsLoopback && api.Scheme == "http"))
            throw new InvalidOperationException("Speech requires HTTPS or a local development server.");

        // Speech WebSockets are rooted at the server origin, outside the REST API base path.
        return new UriBuilder(api)
        {
            Scheme = api.Scheme == "https" ? "wss" : "ws",
            Port = api.IsDefaultPort ? -1 : api.Port,
            Path = translation ? "/realtime/translations" : "/realtime/transcriptions",
            Query = "authRenewal=1",
            Fragment = ""
        }.Uri;
    }

    public Task CommitAsync() => SendJsonAsync(new { type = "transcription.commit" }, _lifetime.Token);

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopping, 1) != 0) return;
        capture.Stop();
        _audio.Writer.TryComplete();
        if (_translation || Volatile.Read(ref _configurationSent) == 0 || _socket.State != WebSocketState.Open)
        {
            await _lifetime.CancelAsync();
            return;
        }
        _lifetime.CancelAfter(TimeSpan.FromSeconds(25));
        if (_pumpComplete != null) await _pumpComplete;
        await SendJsonAsync(new { type = "transcription.stop" }, _lifetime.Token);
    }

    private Task? _pumpComplete;

    private void Enqueue(byte[] pcm)
    {
        if (Volatile.Read(ref _stopping) == 0 && !_audio.Writer.TryWrite(pcm))
            Fail(new IOException("Audio could not be sent in time."));
    }

    private void Fail(Exception ex) { _captureError = ex; _lifetime.Cancel(); }

    private Task PumpAudioAsync(CancellationToken ct) => _pumpComplete = SendAudioAsync(ct);

    private async Task SendAudioAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var pcm in _audio.Reader.ReadAllAsync(ct))
                await SendAsync(pcm, WebSocketMessageType.Binary, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The session no longer accepts audio after cancellation.
        }
        catch (Exception ex) { Fail(ex); }
    }

    private Task SendJsonAsync(object payload, CancellationToken ct) =>
        SendAsync(JsonSerializer.SerializeToUtf8Bytes(payload), WebSocketMessageType.Text, ct);

    private async Task SendAsync(byte[] bytes, WebSocketMessageType type, CancellationToken ct)
    {
        await _send.WaitAsync(ct).ConfigureAwait(false);
        try { await _socket.SendAsync(bytes.AsMemory(), type, true, ct).ConfigureAwait(false); }
        finally { _send.Release(); }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        capture.Dispose();
        _socket.Dispose();
        _lifetime.Dispose();
        _send.Dispose();
    }
}
