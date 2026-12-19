using System.Text.Json;
using Gaia.Sdk.Voice;

namespace GaiaDesktop.Tests;

public sealed partial class LiveVoiceSessionTests
{
    private static readonly byte[] VideoKey = [0, 0, 0, 1, 0x67, 66, 0, 31, 0, 0, 1, 0x68, 3, 0, 0, 1, 0x65, 1];
    private static readonly byte[] VideoDelta = [0, 0, 1, 0x41, 1];

    [Theory]
    [InlineData("client", 30)]
    [InlineData("responses", 60)]
    public async Task StreamDetectsFrameGapsAndResumesOnlyWithParameterSets(string mode, int fps)
    {
        using var socket = new Socket();
        const string model = "openai:gpt-live-1.2";
        await using var session = new LiveVoiceSession(socket, model, "conversation", null);
        await ReadyWithCapabilitiesAsync(session, socket, model, "marin", mode, true, true, fps);

        await session.SendVideoAccessUnitAsync(VideoDelta);
        await session.SendVideoAccessUnitAsync(VideoKey);
        using var first = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        Assert.Equal("voice.input.video", first.RootElement.GetProperty("type").GetString());
        var payload = first.RootElement.GetProperty("payload");
        Assert.Equal(1, payload.GetProperty("sequence").GetInt32());
        Assert.Equal(VideoKey, payload.GetProperty("h264").GetBytesFromBase64());
        Assert.False(payload.TryGetProperty("jpeg", out _));

        await session.SendVideoAccessUnitAsync(new byte[131_073]);
        await session.SendVideoAccessUnitAsync(VideoDelta);
        Assert.False(socket.Sent.Reader.TryRead(out _));
        await session.SendAudioAsync(new byte[1920]);
        Assert.True(socket.Sent.Reader.TryRead(out _));

        await Task.Delay(TimeSpan.FromMilliseconds(1000d / fps));
        await session.SendVideoAccessUnitAsync(VideoKey);
        using var resumed = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        var next = resumed.RootElement.GetProperty("payload");
        Assert.Equal(4, next.GetProperty("sequence").GetInt32());
        Assert.True(next.GetProperty("timestampMs").GetInt64() > payload.GetProperty("timestampMs").GetInt64());
        Assert.Equal(VideoKey, next.GetProperty("h264").GetBytesFromBase64());

        await Task.Delay(TimeSpan.FromMilliseconds(1000d / fps));
        await session.SendVideoAccessUnitAsync(VideoDelta);
        using var predicted = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        Assert.Equal(VideoDelta, predicted.RootElement.GetProperty("payload").GetProperty("h264").GetBytesFromBase64());
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendVideoAccessUnitAsync(new byte[] { 0, 0, 1, 0x65, 1 }));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(61, true)]
    [InlineData(30, false)]
    public async Task StreamingRequiresTheReadyRateAndVideoPermission(int? rate, bool video)
    {
        using var socket = new Socket();
        const string model = "openai:gpt-live-1.2";
        await using var session = new LiveVoiceSession(socket, model, "conversation", null);
        await ReadyWithCapabilitiesAsync(session, socket, model, "marin", "client", true, video, rate);

        await Assert.ThrowsAsync<NotSupportedException>(() => session.SendVideoAccessUnitAsync(VideoKey));
        Assert.False(socket.Sent.Reader.TryRead(out _));
        Assert.True(session.IsOpen);
    }

    [Theory]
    [InlineData("client", null)]
    [InlineData("client", 30)]
    [InlineData("responses", 60)]
    public async Task GptLive12NeverSendsSnapshotsEvenOnOlderServers(string mode, int? rate)
    {
        using var socket = new Socket();
        const string model = "openai:gpt-live-1.2";
        await using var session = new LiveVoiceSession(socket, model, "conversation", null);
        await ReadyWithCapabilitiesAsync(session, socket, model, "marin", mode, true, true, rate);

        byte[] jpeg = [0xff, 0xd8, 0xff, 0xd9, 0xff, 0xd9];
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SendVideoFrameAsync(jpeg));
        Assert.False(socket.Sent.Reader.TryRead(out _));
        await session.SendAudioAsync(new byte[1920]);
        Assert.True(socket.Sent.Reader.TryRead(out _));
    }

    [Theory]
    [InlineData("google:gemini-live-1", "Fola", "client", true)]
    [InlineData("google:gemini-live-duplex-1", "Fola", "client", false)]
    public async Task SendsSingleBoundedFrameOnTheConfiguredVoiceConnection(
        string model, string voice, string delegationMode, bool textContext)
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, model, "conversation", null);
        await ReadyWithCapabilitiesAsync(session, socket, model, voice, delegationMode, textContext, continuousVideo: true);

        var image = new byte[131_072];
        image[0] = image[2] = image[^2] = 0xff;
        image[1] = 0xd8;
        image[^1] = 0xd9;

        await session.SendVideoFrameAsync(image).WaitAsync(TimeSpan.FromSeconds(2));
        using var frame = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        var root = frame.RootElement;
        Assert.Equal("voice.input.video", root.GetProperty("type").GetString());
        Assert.Equal("session", root.GetProperty("sessionId").GetString());
        Assert.Equal(1, root.GetProperty("epoch").GetInt32());
        Assert.Equal(1, root.GetProperty("generation").GetInt32());
        Assert.Equal(image, root.GetProperty("payload").GetProperty("jpeg").GetBytesFromBase64());

        await session.SendVideoFrameAsync(image);
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendVideoFrameAsync(new byte[131_073]));
        await Assert.ThrowsAsync<ArgumentException>(() => session.SendVideoFrameAsync(new byte[12]));

        if (!textContext)
            await Assert.ThrowsAsync<NotSupportedException>(() => session.SendInputAsync("hidden", []));

        Assert.False(socket.Sent.Reader.TryRead(out _));
        await session.SendAudioAsync(new byte[1920]);
        Assert.True(socket.Sent.Reader.TryRead(out _));
        Assert.True(session.IsOpen);
    }

    [Fact]
    public async Task CancelingAnInFlightFrameLeavesTheAudioSocketAlive()
    {
        using var socket = new Socket();
        const string model = "google:gemini-live-1";
        await using var session = new LiveVoiceSession(socket, model, "conversation", null);
        await ReadyWithCapabilitiesAsync(session, socket, model, "Fola", "client", textContext: true, continuousVideo: true);

        using var camera = new CancellationTokenSource();
        socket.BlockNextSend = true;
        var frame = new byte[131_072];
        frame[0] = frame[2] = frame[^2] = 0xff;
        frame[1] = 0xd8;
        frame[^1] = 0xd9;
        var sharing = session.SendVideoFrameAsync(frame, camera.Token);
        await socket.SendEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var speech = session.SendAudioAsync(new byte[1920]);
        camera.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sharing);
        await session.SendVideoFrameAsync(frame);
        socket.ReleaseSend.TrySetResult();

        await speech;
        await session.SetOutputMutedAsync(true);
        using var accepted = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        Assert.Equal("voice.input.video", accepted.RootElement.GetProperty("type").GetString());
        Assert.True(socket.Sent.Reader.TryRead(out var pcm));
        Assert.NotEmpty(pcm!);
        using var control = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        Assert.Equal("voice.output.control", control.RootElement.GetProperty("type").GetString());
        Assert.False(socket.Sent.Reader.TryRead(out _));
        Assert.True(session.IsOpen);
    }

    [Fact]
    public async Task UnadvertisedCameraCannotUseTheVoiceSocket()
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, "openai:gpt-live-1", "conversation", null);
        await ReadyAsync(session, socket);
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SendVideoFrameAsync(new byte[] { 0xff, 0xd8, 0xff, 0xd9 }));
        Assert.False(socket.Sent.Reader.TryRead(out _));
        Assert.True(session.IsOpen);
    }

    [Theory]
    [InlineData("openai:gpt-live-1.1")]
    [InlineData("openai:gpt-live-1.2")]
    [InlineData("azure:gpt-live-1.1")]
    public async Task DisabledVideoRejectsFramesWhileKeepingTheCallOpen(string model)
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, model, "conversation", null);
        await ReadyWithCapabilitiesAsync(session, socket, model, "marin", "client", textContext: true, continuousVideo: false);

        var jpeg = new byte[] { 0xff, 0xd8, 0xff, 0xd9, 0xff, 0xd9 };
        await Assert.ThrowsAsync<NotSupportedException>(() => session.SendVideoFrameAsync(jpeg));
        Assert.False(socket.Sent.Reader.TryRead(out _));

        await session.SendAudioAsync(new byte[1920]);
        Assert.True(socket.Sent.Reader.TryRead(out _));
        Assert.True(session.IsOpen);
    }

    private static async Task ReadyWithCapabilitiesAsync(
        LiveVoiceSession session, Socket socket, string model, string voice, string delegationMode, bool textContext,
        bool continuousVideo, int? videoStreamFps = null)
    {
        await session.ConfigureAsync(new() { Voice = voice, DelegationMode = delegationMode });
        using var configuration = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        var payload = configuration.RootElement.GetProperty("payload");
        Assert.Equal(model, payload.GetProperty("modelId").GetString());
        Assert.Equal(delegationMode, payload.GetProperty("delegationMode").GetString());
        Assert.Equal(voice, payload.GetProperty("voice").GetString());

        socket.Event("voice.session.ready", 1, new
        {
            voice,
            model = new
            {
                id = model,
                runtime = "live",
                protocolVersion = 1,
                websocketRoute = "/live",
                audio = new { encoding = "pcm16le", sampleRate = 24000, channels = 1 },
                capabilities = new { continuousVideo, textContext, videoStreamFps }
            }
        });

        await session.ReceiveAsync();
    }
}
