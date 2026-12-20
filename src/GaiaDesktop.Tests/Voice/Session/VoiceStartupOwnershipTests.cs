using System.Reflection;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Services.Dispatching;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Services.Voice;
using GaiaDesktop.Shared.Models.Prompts;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Prompts;
using GaiaDesktop.Shared.Services.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Tests.Projects;

namespace GaiaDesktop.Tests;

public sealed class VoiceStartupOwnershipTests
{
    [Fact]
    public async Task EndingDuringDefaultPromptLookupDoesNotCreateAnEmptyChat()
    {
        var prompt = new TaskCompletionSource<DefaultPromptResolution>(TaskCreationOptions.RunContinuationsAsynchronously);
        var creates = 0;
        var notifications = 0;
        using var chat = ProjectChatNamingTests.CreateViewModel((method, args) =>
        {
            if (method.Name == "RunOnUIThreadAsync")
            {
                ((Action)args![0]!)();

                return Task.CompletedTask;
            }

            if (method.Name == "ResolveAsync")
                return prompt.Task;

            if (method.Name == "CreateConversationAsync")
                creates++;

            if (method.Name == "Display")
                notifications++;

            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        });
        chat.CurrentConversation = new() { Model = "fixture" };
        var starting = chat.StartRealtimeCallCommand.ExecuteAsync(null);
        Assert.False(starting.IsCompleted);
        await chat.EndRealtimeCallCommand.ExecuteAsync(null);
        prompt.SetResult(new(DefaultPromptResolutionStatus.Unavailable));
        await starting.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(0, creates);
        Assert.Equal(0, notifications);
        Assert.Equal("Disconnected", chat.RealtimeCallStatus);
    }

    [Theory]
    [InlineData(false, "end")]
    [InlineData(false, "leave")]
    [InlineData(false, "dispose")]
    [InlineData(false, "logout")]
    [InlineData(true, "end")]
    [InlineData(true, "leave")]
    [InlineData(true, "dispose")]
    [InlineData(true, "logout")]
    public async Task InterruptedStartupCannotTakeOverAnotherCallWhenTheDispatcherResumes(bool live, string interrupt)
    {
        using var coordinator = new VoiceCallCoordinator();
        var previous = new object();
        var stopped = false;
        await coordinator.AcquireAsync(previous, () =>
        {
            stopped = true;

            return Task.CompletedTask;
        }, CancellationToken.None);

        var events = new EventAggregator();
        var pending = new Queue<Action>();
        var pause = false;
        var dispatcher = new QueuedDispatcherService(action =>
        {
            if (pause)
                pending.Enqueue(action);
            else
                action();

            return true;
        });
        using var page = new VoiceChatViewModel(
            dispatcher, Stub<IAudioSessionService>(), Stub<IUserSettingsService>(),
            Stub<IDefaultPromptResolver>(), Stub<IWindowsClipboardService>(),
            Stub<IRealtimeProviderService>(), Stub<IRealtimeVoiceSessionService>(),
            callCoordinator: coordinator, events: events);
        page.BackgroundModeEnabled = false;

        if (live)
            page.SelectedVoiceModel = new VoiceModelDto { Runtime = "live", ProtocolVersion = 1, WebsocketRoute = "/live" };

        // Start yields to the dispatcher before it can ask the previous owner to stop.
        pause = true;
        var start = page.StartSessionCommand.ExecuteAsync(null);

        Assert.False(start.IsCompleted);
        Assert.NotEmpty(pending);

        var stop = Task.CompletedTask;
        switch (interrupt)
        {
            case "end":
                stop = page.EndSessionCommand.ExecuteAsync(null);
                break;
            case "leave":
                stop = page.HandlePageNavigatedFromAsync();
                break;
            case "dispose":
                page.Dispose();
                break;
            case "logout":
                events.PublishLogoutRequested(new());
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(interrupt));
        }

        pause = false;

        while (pending.TryDequeue(out var action))
            action();

        await Task.WhenAll(start, stop).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(stopped);
        Assert.True(coordinator.IsActive);
        Assert.Equal("Disconnected", page.ConnectionStatus);
        coordinator.Release(previous);
        Assert.False(coordinator.IsActive);
    }

    private static T Stub<T>() where T : class =>
        DispatchProxy.Create<T, ChatImageDraftSettingsTests.InterfaceStub>();
}
