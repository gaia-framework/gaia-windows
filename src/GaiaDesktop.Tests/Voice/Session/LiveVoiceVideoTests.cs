using System.Text.Json;
using Gaia.Sdk.Voice;

namespace GaiaDesktop.Tests;

public sealed partial class LiveVoiceSessionTests
{
    [Theory]
    [InlineData("google:gemini-live-1", true)]
    [InlineData("google:gemini-live-duplex-1", false)]
    public async Task SendsSingleBoundedFrameOnTheConfiguredVoiceConnection(string model, bool textContext)
    {
        using var socket = new Socket();
        await using var session = new LiveVoiceSession(socket, model, "conversation", null);
        await ReadyWithCameraAsync(session, socket, model, textContext);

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
        await ReadyWithCameraAsync(session, socket, model, true);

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

    private static async Task ReadyWithCameraAsync(LiveVoiceSession session, Socket socket, string model, bool textContext)
    {
        await session.ConfigureAsync(new() { Voice = "Fola", DelegationMode = "client" });
        using var configuration = JsonDocument.Parse(await socket.Sent.Reader.ReadAsync());
        var payload = configuration.RootElement.GetProperty("payload");
        Assert.Equal(model, payload.GetProperty("modelId").GetString());
        Assert.Equal("client", payload.GetProperty("delegationMode").GetString());
        Assert.Equal("Fola", payload.GetProperty("voice").GetString());

        socket.Event("voice.session.ready", 1, new
        {
            voice = "Fola",
            model = new
            {
                id = model,
                runtime = "live",
                protocolVersion = 1,
                websocketRoute = "/live",
                audio = new { encoding = "pcm16le", sampleRate = 24000, channels = 1 },
                capabilities = new { continuousVideo = true, textContext }
            }
        });

        await session.ReceiveAsync();
    }
}
