using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceTerminalCleanupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TerminalLiveEventDisposesCallEvenWithoutAPhysicalCloseFrame(bool dedicatedPage)
    {
        var type = dedicatedPage ? typeof(VoiceChatViewModel) : typeof(ChatPageViewModel);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var stopped = 0;
        object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "RunOnUIThreadAsync")
            {
                ((Action)args![0]!)();

                return Task.CompletedTask;
            }

            if (method.Name == "StopRecording")
                stopped++;

            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        }

        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = Handle;

            return proxy;
        }

        var constructor = type.GetConstructors().Single();
        var page = constructor.Invoke(constructor.GetParameters().Select(p => p.ParameterType.IsInterface ? Stub(p.ParameterType) : null).ToArray());
        var live = (LiveCallViewModel)type.GetProperty("LiveCall")!.GetValue(page)!;
        var session = (ILiveVoiceSession)Stub(typeof(ILiveVoiceSession));
        var open = true;
        var disposed = false;
        ((ChatImageDraftSettingsTests.InterfaceStub)session).Handler = (method, _) =>
        {
            if (method.Name == "get_IsOpen")
                return open;

            if (method.Name == "ReceiveAsync")
            {
                open = false; // The recovering SDK marks the logical session ended while returning this event.

                return Task.FromResult(new RealtimeVoiceSessionMessage { Kind = RealtimeVoiceSessionMessageKind.Text, Text = JsonSerializer.Serialize(new { version = 1, type = "voice.session.closed", sessionId = "s", epoch = 1, generation = 1, sequence = 2, payload = new { state = "closed", reason = "duration_limit" } }) });
            }

            if (method.Name == "DisposeAsync")
            {
                disposed = true;

                return ValueTask.CompletedTask;
            }

            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        };
        live.Begin(session);
        await live.ApplyAsync(JsonSerializer.SerializeToElement(new { version = 1, type = "voice.session.ready", sessionId = "s", epoch = 1, generation = 1, sequence = 1, payload = new { recording = new { allowed = false } } }));

        var field = type.GetField(dedicatedPage ? "_realtimeSession" : "_realtimeVoiceSession", flags)!;
        field.SetValue(page, session);

        var lifetime = new CancellationTokenSource();
        type.GetField(dedicatedPage ? "_cts" : "_realtimeVoiceCts", flags)!.SetValue(page, lifetime);

        using var timer = new CancellationTokenSource();

        if (!dedicatedPage)
            type.GetField("_realtimeDurationCts", flags)!.SetValue(page, timer);

        try
        {
            var loop = type.GetMethod(dedicatedPage ? "ReceiveLoopAsync" : "ReceiveRealtimeVoiceLoopAsync", flags)!;
            await ((Task)loop.Invoke(page, [session, lifetime.Token])!).WaitAsync(TimeSpan.FromSeconds(3));

            Assert.True(disposed);
            Assert.Null(field.GetValue(page));
            Assert.False(live.Ready);
            Assert.True(live.Enabled); // Durable history and task observation are retained.
            Assert.True(stopped > 0);

            if (!dedicatedPage)
                Assert.Null(type.GetField("_realtimeDurationCts", flags)!.GetValue(page));
        }
        finally
        {
            if (page is IDisposable disposable)
                disposable.Dispose();
            else
                live.Dispose();
        }
    }
}
