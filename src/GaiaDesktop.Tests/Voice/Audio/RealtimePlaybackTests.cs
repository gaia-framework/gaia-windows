using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Services.Audio;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.ViewModels.Voice;
using NAudio.Wave;

namespace GaiaDesktop.Tests;

public sealed class RealtimePlaybackTests
{
    private const string Waiting = "realtime.response.continuation.waiting_for_playback";

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task SpeechDuringPlaybackDoesNotBlockTheReceiveLoopOrReleaseTheContinuation(bool supported, bool tagged)
    {
        var call = new Call();
        var player = new RealtimePlayback();
        Assert.True(player.Accept("response.output_audio.delta", Delta("a")));
        var wait = call.WaitAsync(player, "a", supported);
        await call.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(wait.IsCompleted);
        Assert.True(player.Accept("input_audio_buffer.speech_started", tagged ? Delta("a") : JsonSerializer.SerializeToElement(new { }), out var cleared));
        Assert.True(cleared);
        await wait.WaitAsync(TimeSpan.FromSeconds(3));
        call.Drained.SetResult();
        Assert.False(player.Accept("response.output_audio.delta", Delta("a")));
        Assert.False(player.Accept("response.output_audio_transcript.delta", Delta("a")));
        Assert.True(player.Accept("response.output_audio.delta", Delta("b")));
        Assert.False(player.Accept("response.done", Delta("a")));
        Assert.False(player.Accept(Waiting, Delta("a")));
        await call.WaitAsync(player, "b", true);
        await call.WaitAsync(player, "b", true);
        Assert.Equal(["b"], call.Completed);
        Assert.Equal(supported ? ["a"] : Array.Empty<string>(), call.Cancelled);
        Assert.Equal(0, call.OtherSends);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("failed")]
    public async Task ProviderTerminationWhileDrainingDoesNotReleaseTheContinuation(string status)
    {
        var call = new Call();
        var player = new RealtimePlayback();
        player.Accept("response.output_audio.delta", Delta("a"));
        var wait = call.WaitAsync(player, "a", true);
        await call.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var cancelled = JsonSerializer.SerializeToElement(new { response = new { id = "a", status } });
        Assert.False(player.Accept("response.done", cancelled));
        await wait.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(player.Accept("response.output_audio.delta", Delta("a")));
        Assert.Empty(call.Completed);
        Assert.Equal(["a"], call.Cancelled);
    }

    [Fact]
    public async Task AToolOnlyTurnStillWaitsForAnyEarlierAudioInTheDeviceQueue()
    {
        var call = new Call();
        var player = new RealtimePlayback();
        player.Accept("response.output_audio.delta", Delta("spoken"));
        player.Accept("response.created", Delta("tool"));
        Assert.True(player.Accept("response.done", ToolResult("tool")));
        var wait = call.WaitAsync(player, "tool", true, "tool_outputs_ready");
        await call.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(call.Completed);
        call.Drained.SetResult();
        await wait.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(["tool"], call.Completed);
        Assert.Equal(0, call.OtherSends);
    }

    [Theory]
    [InlineData("old")]
    [InlineData("unrelated")]
    public async Task LateTaggedSpeechCannotClearTheNewerResponse(string owner)
    {
        var call = new Call();
        var player = new RealtimePlayback();
        player.Accept("response.output_audio.delta", Delta("old"));
        player.Accept("response.output_audio.delta", Delta("new"));
        var wait = call.WaitAsync(player, "new", true);
        await call.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var accepted = player.Accept("input_audio_buffer.speech_started", Delta(owner), out var cleared);
        call.Drained.SetResult();
        await wait.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(cleared);
        Assert.False(accepted);
        Assert.Equal(["new"], call.Completed);
        Assert.Empty(call.Cancelled);
    }

    [Fact]
    public async Task UnannouncedToolCannotDisplaceAnActiveReplyOrPendingReceipt()
    {
        var call = new Call();
        var player = new RealtimePlayback();
        player.Accept("response.output_audio.delta", Delta("spoken"));
        Assert.False(player.Accept("response.done", ToolResult("tool")));
        Assert.True(player.Accept("response.done", JsonSerializer.SerializeToElement(
            new { response = new { id = "spoken", status = "completed" } })));
        Assert.False(player.Accept("response.done", ToolResult("tool", "failed")));
        var wait = call.WaitAsync(player, "spoken", true);
        await call.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(player.Accept("response.done", ToolResult("tool")));
        Assert.False(player.Accept(Waiting, JsonSerializer.SerializeToElement(new
            { responseId = "tool", reason = "tool_outputs_ready" })));
        call.Drained.SetResult();
        await wait.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(["spoken"], call.Completed);
        Assert.Empty(call.Cancelled);
    }

    [Fact]
    public async Task ADecisionCueWithNoAudioCanFinishWithoutReplayingTheDecision()
    {
        var call = new Call();
        var player = new RealtimePlayback();
        await call.WaitAsync(player, "cue", true, "approval_decision_cue");
        await call.WaitAsync(player, "cue", true, "approval_decision_cue");
        Assert.Equal(["cue"], call.Completed);
        Assert.False(call.Started.Task.IsCompleted);
        Assert.Equal(0, call.OtherSends);
        player.Interrupt();
        Assert.False(player.Accept(Waiting, JsonSerializer.SerializeToElement(new { reason = "approval_decision_cue" })));
    }

    [Fact]
    public void MissingOrInterruptedAudioIsNotProofOfACompletedTool()
    {
        var player = new RealtimePlayback();
        var wait = JsonSerializer.SerializeToElement(new { reason = "tool_outputs_ready", responseId = "tool" });
        Assert.False(player.Accept(Waiting, wait));
        player.Accept("response.done", ToolResult("tool", "in_progress"));
        Assert.False(player.Accept(Waiting, wait));
        player.Accept("response.done", ToolResult("tool"));
        Assert.True(player.Accept(Waiting, wait));
        Assert.False(player.Accept(Waiting, JsonSerializer.SerializeToElement(new { reason = "tool_outputs_ready", responseId = "other" })));
        player.Interrupt();
        Assert.False(player.Accept("response.done", ToolResult("tool")));
        Assert.False(player.Accept(Waiting, wait));
    }

    private static JsonElement ToolResult(string id, string status = "completed") => JsonSerializer.SerializeToElement(new
    {
        response = new { id, status = "completed", output = new[] { new { type = "function_call", status } } }
    });

    [Fact]
    public async Task TimeoutIsNotCompletion()
    {
        var call = new Call();
        var player = new RealtimePlayback(TimeSpan.FromMilliseconds(20));
        player.Accept("response.output_audio.delta", Delta("a"));
        await call.WaitAsync(player, "a", true).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(call.Completed);
        Assert.Equal(["a"], call.Cancelled);
        Assert.False(player.Accept(Waiting, Delta("a")));
        Assert.False(player.Accept("response.output_audio.delta", Delta("a")));
        Assert.True(player.Accept("response.output_audio.delta", Delta("recovery")));
        Assert.Equal(0, call.OtherSends);
    }

    [Fact]
    public async Task AResetDetachesEvenAReceiptThatIsStillSending()
    {
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = new Call { Sending = sending };
        var player = new RealtimePlayback();
        var wait = old.WaitAsync(player, "cue", true, "approval_decision_cue");
        await old.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        try
        {
            player.Reset();
            Assert.True(player.Accept("response.output_audio.delta", Delta("spoken")));
            Assert.True(player.Accept("response.done", JsonSerializer.SerializeToElement(
                new { response = new { id = "spoken", status = "completed" } })));
            Assert.True(player.Accept("response.done", ToolResult("tool")));
        }
        finally
        {
            sending.SetResult();
            await wait.WaitAsync(TimeSpan.FromSeconds(3));
        }

        var current = new Call();
        current.Drained.SetResult();
        await current.WaitAsync(player, "tool", true, "tool_outputs_ready");
        Assert.Equal(["tool"], current.Completed);
        Assert.Empty(current.Cancelled);
    }

    [Fact]
    public async Task ANewCallCannotInheritPlaybackOrSendReceiptsFromTheOldSession()
    {
        var call = new Call();
        var player = new RealtimePlayback();
        player.Accept("response.output_audio.delta", Delta("a"));
        var wait = call.WaitAsync(player, "a", true);
        await call.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        player.Reset();
        await wait.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(call.Completed);
        Assert.Empty(call.Cancelled);
        Assert.False(player.Accept(Waiting, Delta("a")));
        Assert.Equal(0, call.OtherSends);
    }

    [Fact]
    public void NativeOutputRequiresADeviceReceiptIncludingUnderrunPaddingAndPartialPackets()
    {
        var provider = new StreamingWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(48000, 1));
        var buffer = new byte[256];
        provider.Read(buffer, 0, 256);
        provider.Enqueue(new byte[300]);
        provider.Read(buffer, 0, 256);
        Assert.False(provider.PlayedThrough(512));
        provider.Read(buffer, 0, 256);
        Assert.False(provider.PlayedThrough(555));
        Assert.True(provider.PlayedThrough(556));
        provider.Clear();
        Assert.False(provider.PlayedThrough(768));
    }

    private static JsonElement Delta(string id) => JsonSerializer.SerializeToElement(new { response_id = id, delta = "AQI=" });

    private sealed class Call
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource? Sending { get; init; }

        public List<string> Completed { get; } = [];

        public List<string> Cancelled { get; } = [];

        public int OtherSends { get; private set; }

        public Task WaitAsync(RealtimePlayback player, string id, bool playbackCancellation, string? reason = null)
        {
            var responseId = reason == "approval_decision_cue" ? null : id;
            var message = JsonSerializer.SerializeToElement(new { responseId, continuationId = id, playbackCancellation, reason });
            Assert.True(player.Accept(Waiting, message));
            return player.WaitAsync(message, Stub<IRealtimeVoiceSession>(), Stub<IAudioSessionService>(), new(null), default);
        }

        private T Stub<T>() where T : class
        {
            var proxy = DispatchProxy.Create<T, ChatImageDraftSettingsTests.InterfaceStub>();
            ((ChatImageDraftSettingsTests.InterfaceStub)(object)proxy).Handler = (method, args) =>
            {
                switch (method.Name)
                {
                    case "get_IsOpen":
                        return true;
                    case "WaitForPlaybackCompletionAsync":
                        Started.TrySetResult();
                        return Drained.Task;
                    case "SendPlaybackCompletedAsync":
                        Completed.Add((string)args![0]!);
                        if (Sending != null)
                            Started.TrySetResult();
                        return Sending?.Task ?? Task.CompletedTask;
                    case "SendPlaybackCancelledAsync":
                        Cancelled.Add((string)args![0]!);
                        return Task.CompletedTask;
                    default:
                        OtherSends++;
                        return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
                }
            };

            return proxy;
        }
    }
}
