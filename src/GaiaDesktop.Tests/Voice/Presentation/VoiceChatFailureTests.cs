using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Services.Voice;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class VoiceChatFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaptureSendFailureIsVisibleWhenTechnicalMessagesAreHiddenButExpectedCancellationIsQuiet(bool cancelled)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var closes = 0;
        using var lifetime = new CancellationTokenSource();
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "RunOnUIThreadAsync")
                {
                    ((Action)args![0]!)();

                    return Task.CompletedTask;
                }

                if (method.Name == "get_IsOpen")
                    return true;

                if (method.Name == "SendAudioAsync")
                {
                    if (cancelled)
                        lifetime.Cancel();

                    return Task.FromException(cancelled ? new OperationCanceledException(lifetime.Token) : new IOException("secret transport detail"));
                }

                if (method.Name == "CloseAsync")
                {
                    closes++;

                    return Task.CompletedTask;
                }

                if (method.Name == "DisposeAsync")
                {
                    disposed.TrySetResult();

                    return ValueTask.CompletedTask;
                }

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };

            return proxy;
        }

        var constructor = typeof(VoiceChatViewModel).GetConstructors().Single();
        using var page = (VoiceChatViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.IsOptional ? null : Stub(p.ParameterType)).ToArray());
        page.SelectedVoiceModel = new VoiceModelDto
        {
            Runtime = "live",
            ProtocolVersion = 1,
            WebsocketRoute = "/live"
        };

        var session = (ILiveVoiceSession)Stub(typeof(ILiveVoiceSession));
        page.LiveCall.Begin(session);
        await page.LiveCall.ApplyAsync(JsonSerializer.SerializeToElement(new { type = "voice.session.ready", sessionId = "s", conversationId = "c", payload = new { recording = new { allowed = false } } }));
        typeof(VoiceChatViewModel).GetField("_realtimeSession", flags)!.SetValue(page, session);
        typeof(VoiceChatViewModel).GetField("_cts", flags)!.SetValue(page, lifetime);
        typeof(VoiceChatViewModel).GetMethod("OnAudioChunkCaptured", flags)!.Invoke(page, [new byte[1920]]);

        Assert.False(page.ShowRealtimeDetails);

        if (cancelled)
        {
            Assert.Empty(page.LiveCall.Error);
            Assert.Equal(0, closes);
        }
        else
        {
            await disposed.Task.WaitAsync(TimeSpan.FromSeconds(3));

            Assert.Equal(1, closes);
            Assert.Contains("microphone connection failed", page.LiveCall.Error);
            Assert.DoesNotContain("secret", page.LiveCall.Error);
            Assert.True(page.LiveCall.Enabled);
            Assert.False(page.LiveCall.Ready);
            Assert.Equal("Disconnected", page.ConnectionStatus);
        }
    }

    [Fact]
    public async Task StartupFailureIsVisibleOnNormalLiveScreenWithoutAnOwnedConversation()
    {
        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "RunOnUIThreadAsync")
                {
                    ((Action)args![0]!)();

                    return Task.CompletedTask;
                }

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };

            return proxy;
        }

        var constructor = typeof(VoiceChatViewModel).GetConstructors().Single();
        using var page = (VoiceChatViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.IsOptional ? null : Stub(p.ParameterType)).ToArray());
        page.SelectedVoiceModel = new VoiceModelDto
        {
            Runtime = "live",
            ProtocolVersion = 1,
            WebsocketRoute = "/live"
        };

        var connect = typeof(VoiceChatViewModel).GetMethod("ConnectAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await ((Task)connect.Invoke(page, [])!).WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(page.ShowRealtimeDetails);
        Assert.True(page.LiveCall.Enabled);
        Assert.Contains("could not start", page.LiveCall.Error);
        Assert.Equal("Disconnected", page.ConnectionStatus);
        Assert.False(page.LiveCall.Ready);
    }

    [Fact]
    public async Task LivePlaybackFailureReachesTheOwningReceiveLoopInsteadOfBeingTreatedAsInvalidJson()
    {
        var expected = new InvalidOperationException("Output device failed.");
        object Stub(Type type)
        {
            var proxy = DispatchProxy.Create(type, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "RunOnUIThreadAsync")
                {
                    ((Action)args![0]!)();

                    return Task.CompletedTask;
                }

                if (method.Name == "PlayAudioFromBase64")
                    return Task.FromException(expected);

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };

            return proxy;
        }

        var constructor = typeof(VoiceChatViewModel).GetConstructors().Single();
        using var page = (VoiceChatViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.IsOptional ? null : Stub(p.ParameterType)).ToArray());
        page.LiveCall.Begin((ILiveVoiceSession)Stub(typeof(ILiveVoiceSession)));
        await page.LiveCall.ApplyAsync(JsonSerializer.SerializeToElement(new { type = "voice.session.ready", sessionId = "session", conversationId = "conversation", payload = new { recording = new { allowed = false } } }));

        var payload = JsonSerializer.Serialize(new { type = "voice.audio.delta", sessionId = "session", payload = new { audioSequence = 1, audio = "AAA=" } });
        var handler = typeof(VoiceChatViewModel).GetMethod("HandleTextMessageAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => (Task)handler.Invoke(page, [payload])!);

        Assert.Same(expected, error);
        Assert.Empty(page.Messages); // Never copy the event/audio payload into a diagnostic message.
    }
}
