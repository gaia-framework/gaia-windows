using System.Reflection;
using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Voice;
using GaiaDesktop.Shared.Models.Realtime;

namespace GaiaDesktop.Tests;

public sealed class VoiceModelSelectionTests
{
    private static VoiceModelDto ManagedAzure() => new()
    {
        Id = "azure:gpt-live-1.1",
        Provider = "azure",
        ProviderModel = "gpt-live-1.1",
        Runtime = "live",
        ProtocolVersion = 1,
        WebsocketRoute = "/live",
        Availability = new() { Configured = true },
        DefaultVoice = "marin",
        Voices = [new() { Id = "marin" }, new() { Id = "cedar" }]
    };

    [Theory]
    [InlineData("assistant", "Assistant")]
    [InlineData("user", "You")]
    [InlineData("Guest speaker", "Guest speaker")]
    public void VoiceCaptionsLabelSpeakersWithoutChangingTheOriginalRole(string role, string label)
    {
        var caption = new VoiceCaptionViewModel("entry", role);
        Assert.Equal(label, caption.SpeakerLabel);
        Assert.Equal(role, caption.Speaker);
    }

    [Fact]
    public async Task LiveOnlyAzureLoadsWithoutARealtimeDeployment()
    {
        var azure = ManagedAzure();
        var queue = new Queue<Action>();
        using var page = Create(queue, new() { Models = [azure] });
        var pending = page.LoadRealtimeProvidersAsync();
        Drain(queue);
        await pending.WaitAsync(TimeSpan.FromSeconds(2));
        Drain(queue);

        Assert.Same(azure, page.SelectedVoiceModel);
        Assert.Equal("azure", Assert.Single(page.RealtimeProviders).Name);
        Assert.Same(page.RealtimeProviders[0], page.SelectedRealtimeProvider);
        Assert.Equal("marin", page.SelectedRealtimeVoice?.Id);
        Assert.Equal("azure", page.Platform);
        Assert.Equal("gpt-live-1.1 · AZURE", azure.DisplayLabel);
        var model = System.Text.Json.JsonSerializer.SerializeToElement(azure, Gaia.Sdk.Core.GaiaJson.Options);
        Assert.False(model.TryGetProperty("displayLabel", out _));
        Assert.False(page.ShowRealtimeDetails);
    }

    [Fact]
    public async Task FailedCatalogRefreshClearsOldOptionsAndCanRetryWithoutStartingACall()
    {
        var queue = new Queue<Action>();
        var catalog = new VoiceCatalogDto { Models = [ManagedAzure()] };
        var loads = new Queue<Task<VoiceCatalogDto>>();
        loads.Enqueue(Task.FromResult(catalog));
        loads.Enqueue(Task.FromException<VoiceCatalogDto>(new HttpRequestException("PRIVATE_PROVIDER_DETAIL")));
        loads.Enqueue(Task.FromResult(new VoiceCatalogDto()));
        loads.Enqueue(Task.FromResult(catalog));
        using var page = Create(queue, load: loads.Dequeue);

        async Task RefreshAsync()
        {
            var pending = page.RefreshVoiceModelsCommand.ExecuteAsync(null);
            Drain(queue);
            await pending.WaitAsync(TimeSpan.FromSeconds(2));
            Drain(queue);
        }

        await RefreshAsync();
        Assert.Same(catalog.Models[0], page.SelectedVoiceModel);

        await RefreshAsync();
        Assert.True(page.CatalogUnavailable);
        Assert.DoesNotContain("PRIVATE_PROVIDER_DETAIL", page.SetupError);
        Assert.Null(page.SelectedVoiceModel);
        Assert.Null(page.SelectedRealtimeVoice);
        Assert.Empty(page.VoiceModels);
        Assert.False(page.StartSessionCommand.CanExecute(null));

        await RefreshAsync();
        Assert.True(page.CatalogUnavailable);
        Assert.Contains("No voice providers", page.SetupError);
        Assert.False(page.CanConnect);

        await RefreshAsync();
        Assert.False(page.CatalogUnavailable);
        Assert.False(page.HasSetupError);
        Assert.True(page.CanConnect);
        Assert.Same(catalog.Models[0], page.SelectedVoiceModel);
        Assert.False(page.IsSessionActive);
    }

    [Fact]
    public void MixedCatalogKeepsEnabledRealtimeDefaultsAndIgnoresUnusableModels()
    {
        var live = ManagedAzure();
        var realtime = new VoiceModelDto
        {
            Id = "azure:gpt-realtime-2.1",
            Provider = "azure",
            ProviderModel = "gpt-realtime-2.1",
            Availability = new() { Configured = true }
        };
        var unsupported = ManagedAzure();
        unsupported.Provider = "unsupported";
        unsupported.ProtocolVersion = 2;
        var disabled = ManagedAzure();
        disabled.Provider = "disabled";
        disabled.Availability.Configured = false;
        var azure = new RealtimeProviderInfoDto
        {
            Name = "azure", Enabled = true, DefaultModel = realtime.ProviderModel
        };
        var models = new[] { live, realtime, unsupported, disabled };
        var providers = RealtimeProviderSelection.ForCalls(new() { Providers = [azure] }, models);
        Assert.Same(azure, Assert.Single(providers));
        Assert.Same(realtime, RealtimeProviderSelection.SelectModel(models, azure));
        Assert.Same(live, RealtimeProviderSelection.SelectModel([live], azure));
    }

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

    private static VoiceChatViewModel Create(Queue<Action> queue, VoiceCatalogDto? catalog = null,
        Func<Task<VoiceCatalogDto>>? load = null)
    {
        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "GetVoiceModelsAsync" && load != null)
                    return load();

                if (method.Name == "GetVoiceModelsAsync" && catalog != null)
                    return Task.FromResult(catalog);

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
