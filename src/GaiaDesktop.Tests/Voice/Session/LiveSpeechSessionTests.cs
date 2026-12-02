using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Gaia.Sdk.Authentication;
using Gaia.Sdk.Core;
using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.Services.Audio;

namespace GaiaDesktop.Tests.Voice.Session;

public sealed class LiveSpeechSessionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoppingDuringHandshakeCompletesWithoutStartingCapture(bool translation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var listener = StartListener(out var address);
        var auth = new TestAuth(address + "api/v1");
        using var http = new HttpClient();
        using var capture = new TestCapture();
        using var session = new LiveSpeechSession(auth, auth, new WebSocketRenewalFactory(http, auth, auth, auth), capture);

        var run = session.RunAsync(translation, "sample", "manual", "es", _ => { }, timeout.Token);
        await listener.GetContextAsync().WaitAsync(timeout.Token);
        await session.StopAsync();
        await run.WaitAsync(timeout.Token);

        Assert.False(capture.Started);
    }

    private static HttpListener StartListener(out string address)
    {
        using var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        address = $"http://localhost:{((IPEndPoint)port.LocalEndpoint).Port}/";
        port.Stop();
        var listener = new HttpListener();
        listener.Prefixes.Add(address);
        listener.Start();
        return listener;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitsForConfiguredBeforeSendingAudioAndStops(bool translation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var ct = timeout.Token;
        using var listener = StartListener(out var address);
        var auth = new TestAuth(address + "api/v1");
        using var http = new HttpClient();
        using var capture = new TestCapture();
        using var session = new LiveSpeechSession(auth, auth, new WebSocketRenewalFactory(http, auth, auth, auth), capture);
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string final = translation ? "realtime.translation.output_transcript.done" : "transcription.final";
        var run = session.RunAsync(translation, "sample", "manual", "es", message =>
        {
            if (message.GetProperty("type").GetString() == final) seen.TrySetResult();
        }, ct);
        var request = await listener.GetContextAsync().WaitAsync(ct);
        Assert.Equal("Bearer test-session", request.Request.Headers["Authorization"]);
        Assert.Equal(translation ? "/realtime/translations" : "/realtime/transcriptions", request.Request.Url!.AbsolutePath);
        using var socket = (await request.AcceptWebSocketAsync(null)).WebSocket;
        var buffer = new byte[4096];
        var config = await socket.ReceiveAsync(buffer.AsMemory(), ct);
        using var json = JsonDocument.Parse(buffer.AsMemory(0, config.Count));
        string configured;
        if (translation)
        {
            Assert.Equal("es", json.RootElement.GetProperty("payload").GetProperty("targetLanguage").GetString());
            configured = "realtime.translation.configured";
        }
        else
        {
            Assert.Equal("manual", json.RootElement.GetProperty("config").GetProperty("turnDetection").GetString());
            configured = "transcription.configured";
        }
        Assert.False(capture.Started);
        async Task Emit(string type) => await socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(new { type }).AsMemory(), WebSocketMessageType.Text, true, ct);
        await Emit(configured);
        var audio = await socket.ReceiveAsync(buffer.AsMemory(), ct);
        Assert.Equal(WebSocketMessageType.Binary, audio.MessageType);
        Assert.Equal(TestCapture.Pcm, buffer[..audio.Count]);
        await Emit(final);
        await seen.Task.WaitAsync(ct);
        await session.StopAsync();
        if (!translation)
        {
            var stop = await socket.ReceiveAsync(buffer.AsMemory(), ct);
            using var command = JsonDocument.Parse(buffer.AsMemory(0, stop.Count));
            Assert.Equal("transcription.stop", command.RootElement.GetProperty("type").GetString());
            await Emit("transcription.stopped");
        }
        await run.WaitAsync(ct);
        Assert.False(capture.Started);
    }

    private sealed record TestAuth(string ApiBaseUrl) : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string GetAccessToken() => "test-session";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class TestCapture : IAudioCommunicationsCapture
    {
        public static readonly byte[] Pcm = [0, 0, 12, 0];
        public bool Started { get; private set; }
        public event Action<byte[]>? AudioCaptured;
        public event Action<Exception>? Failed { add { } remove { } }
        public Task StartAsync() { Started = true; AudioCaptured?.Invoke(Pcm); return Task.CompletedTask; }
        public void SetMuted(bool muted) { }
        public void Stop() => Started = false;
        public void Dispose() => Stop();
    }
}
