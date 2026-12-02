using System.Reflection;
using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class VoiceModelSelectionTests
{
    [Fact]
    public void ReplacingVoiceItemsCannotEraseTheNewModelsDefaultSelection()
    {
        var queue = new Queue<Action>();
        var model = Create(queue);
        var original = new RealtimeVoiceInfoDto
        {
            Id = "marin",
            DisplayName = "Marin"
        };
        model.SelectedVoiceModel = Catalog(original);
        Drain(queue);

        var replacement = new RealtimeVoiceInfoDto
        {
            Id = "marin",
            DisplayName = "Marin"
        };
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(model.RealtimeVoices))
                model.SelectedRealtimeVoice = null;
        };
        model.SelectedVoiceModel = Catalog(replacement);
        Drain(queue);

        Assert.Same(replacement, model.SelectedRealtimeVoice);
        Assert.Contains(replacement, model.RealtimeVoices);
    }

    [Fact]
    public void ExplicitVoiceChangeAndEmptyCatalogStillApply()
    {
        var queue = new Queue<Action>();
        var model = Create(queue);
        var marin = new RealtimeVoiceInfoDto
        {
            Id = "marin"
        };
        var cedar = new RealtimeVoiceInfoDto
        {
            Id = "cedar"
        };
        var catalog = Catalog(marin);
        catalog.Voices.Add(cedar);
        model.SelectedVoiceModel = catalog;
        Drain(queue);
        model.SelectedRealtimeVoice = cedar;
        Drain(queue);

        Assert.Same(cedar, model.SelectedRealtimeVoice);
        model.SelectedVoiceModel = new VoiceModelDto();
        Drain(queue);

        Assert.Null(model.SelectedRealtimeVoice);
        Assert.Empty(model.RealtimeVoices);
    }

    [Fact]
    public async Task ReturningToAnActiveCallKeepsItsModelAndVoice()
    {
        var queue = new Queue<Action>();
        var model = Create(queue);
        var voice = new RealtimeVoiceInfoDto
        {
            Id = "marin"
        };
        var live = Catalog(voice);
        model.SelectedVoiceModel = live;
        Drain(queue);
        model.ConnectionStatus = "Ready";

        var loading = model.LoadRealtimeProvidersAsync();
        Drain(queue);
        await loading.WaitAsync(TimeSpan.FromSeconds(2));
        Drain(queue);

        Assert.Same(live, model.SelectedVoiceModel);
        Assert.Same(voice, model.SelectedRealtimeVoice);
    }

    private static VoiceModelDto Catalog(RealtimeVoiceInfoDto voice) => new()
    {
        Id = "live",
        Provider = "openai",
        DefaultVoice = voice.Id,
        Voices = [voice]
    };

    private static VoiceChatViewModel Create(Queue<Action> queue)
    {
        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "RunOnUIThreadAsync")
                {
                    var completion = new TaskCompletionSource();
                    queue.Enqueue(() =>
                    {
                        ((Action)args![0]!)();
                        completion.SetResult();
                    });

                    return completion.Task;
                }

                return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
            };

            return proxy;
        }

        var constructor = typeof(VoiceChatViewModel).GetConstructors().Single();

        return (VoiceChatViewModel)constructor.Invoke(constructor.GetParameters().Select(p => p.IsOptional ? null : Stub(p.ParameterType)).ToArray());
    }

    private static void Drain(Queue<Action> queue)
    {
        while (queue.TryDequeue(out var action))
            action();
    }
}
