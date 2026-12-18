using System.Reflection;
using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Models.Realtime;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Tests;

public sealed class VoiceModelSelectionTests
{
    private static VoiceModelDto ManagedAzure() => ManagedLive("azure", "gpt-live-1.1");

    private static VoiceModelDto ManagedLive(string provider, string modelName) => new()
    {
        Id = $"{provider}:{modelName}",
        Provider = provider,
        ProviderModel = modelName,
        Runtime = "live",
        ProtocolVersion = 1,
        WebsocketRoute = "/live",
        Availability = new() { Configured = true },
        DefaultVoice = "marin",
        Voices = [new() { Id = "marin" }, new() { Id = "cedar" }]
    };

    [Theory]
    [InlineData("meta", "muse-realtime-voice-1.0")]
    [InlineData("openai", "gpt-live-1.2")]
    [InlineData("openai", "gpt-live-1.1")]
    [InlineData("azure", "gpt-live-1.1")]
    public void LiveToolHandlingInheritsDefaultsAndSupportsExplicitOverrides(string provider, string modelName)
    {
        var model = ManagedLive(provider, modelName);
        model.DefaultDelegationMode = "client";
        model.Capabilities.DelegatedWork = true;
        model.Capabilities.DelegationModes = ["client", "responses"];

        var handling = new LiveToolHandlingViewModel(model);
        Assert.True(handling.CanChoose);
        Assert.Null(handling.Mode);

        foreach (var option in handling.Options)
        {
            handling.Selected = option;
            Assert.Equal(option.Mode, handling.Mode);
        }

        model.Capabilities.DelegationModes = null;
        Assert.True(new LiveToolHandlingViewModel(model).CanChoose);

        model.Capabilities.DelegationModes = ["client"];
        var restricted = new LiveToolHandlingViewModel(model) { Selected = handling.Options[2] };
        Assert.False(restricted.CanChoose);
        Assert.Equal("client", restricted.Mode);

        model.Capabilities.DelegatedWork = false;
        Assert.Null(new LiveToolHandlingViewModel(model).Mode);
    }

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
    public void CameraGuidanceFollowsTheSelectedLiveModelAndDeployment()
    {
        var queue = new Queue<Action>();
        using var page = Create(queue);
        var audio = ManagedLive("openai", "gpt-live-1.1");
        audio.Capabilities = new() { TextContext = true, DelegatedWork = true };

        var video = ManagedLive("openai", "gpt-live-1.2");
        video.Capabilities = new() { TextContext = true, DelegatedWork = true, ContinuousVideo = true };

        page.VoiceModels.Add(audio);
        page.VoiceModels.Add(video);
        page.RealtimeProviders = new(RealtimeProviderSelection.ForCalls(null, page.VoiceModels));

        foreach (var model in new[] { video, audio, video })
        {
            page.SelectedVoiceModel = model;
            Drain(queue);

            Assert.Equal(model.ProviderModel, page.SelectedRealtimeModel);
            Assert.Contains(model.Capabilities.ContinuousVideo ? "choose to share" : "unavailable", page.ModelGuidance);
        }

        video.Capabilities.ContinuousVideo = false;
        Assert.Contains("unavailable", page.ModelGuidance);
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
    public void OpenAiCallsRespectSavedModelsBeforeTheLiveDefaultAndLegacyRealtimeDefault()
    {
        var previous = ManagedLive("openai", "gpt-live-1.1");
        var latest = ManagedLive("openai", "gpt-live-1.2");
        var realtime = new VoiceModelDto
        {
            Id = "openai:gpt-realtime-2.1",
            Provider = "openai",
            ProviderModel = "gpt-realtime-2.1",
            IsDefault = true,
            Availability = new() { Configured = true }
        };
        var provider = new RealtimeProviderInfoDto
        {
            Name = "openai", Enabled = true, DefaultModel = realtime.ProviderModel
        };
        var models = new[] { realtime, previous, latest };

        Assert.Same(latest, RealtimeProviderSelection.SelectModel(models, provider));
        Assert.Equal(latest.ProviderModel, Assert.Single(RealtimeProviderSelection.ForCalls(null, models)).DefaultModel);

        previous.IsDefault = true;
        Assert.Same(previous, RealtimeProviderSelection.SelectModel(models, provider));

        previous.IsDefault = false;
        latest.IsDefault = true;
        Assert.Same(latest, RealtimeProviderSelection.SelectModel(models, provider));
        Assert.Same(previous, RealtimeProviderSelection.SelectModel(models, provider, previous.Id));
        Assert.Same(realtime, RealtimeProviderSelection.SelectModel(models, provider, realtime.Id));

        latest.Availability.Configured = false;
        Assert.Same(realtime, RealtimeProviderSelection.SelectModel(models, provider));
    }

    [Fact]
    public async Task OpenAiVoiceChatKeepsAnExplicitOlderModelAcrossCatalogRefresh()
    {
        var queue = new Queue<Action>();
        var previous = ManagedLive("openai", "gpt-live-1.1");
        var latest = ManagedLive("openai", "gpt-live-1.2");
        latest.IsDefault = true;
        string? saved = null;
        using var page = Create(queue, new() { Models = [previous, latest] },
            savedModel: () => saved, saveModel: value => saved = value);

        async Task RefreshAsync()
        {
            var pending = page.LoadRealtimeProvidersAsync();
            Drain(queue);
            await pending.WaitAsync(TimeSpan.FromSeconds(2));
            Drain(queue);
        }

        await RefreshAsync();
        Assert.Same(latest, page.SelectedVoiceModel);
        Assert.Null(saved);

        page.SelectedVoiceModel = previous;
        Drain(queue);
        Assert.Equal(previous.Id, saved);

        previous.Availability.Configured = false;
        await RefreshAsync();
        Assert.Same(latest, page.SelectedVoiceModel);
        Assert.Equal(previous.Id, saved);

        previous.Availability.Configured = true;
        await RefreshAsync();
        Assert.Same(previous, page.SelectedVoiceModel);
    }

    [Fact]
    public void MixedCatalogKeepsEnabledRealtimeDefaultsAndIgnoresUnusableModels()
    {
        var live = ManagedAzure();
        live.IsDefault = true;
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
    public async Task MixedLiveCatalogKeepsManagedGptSelectionAndRecoversWhenItBecomesUnavailable()
    {
        var queue = new Queue<Action>();
        var azure = ManagedAzure();
        var openAi = ManagedLive("openai", "gpt-live-1.1");

        var realtime = new VoiceModelDto
        {
            Id = "azure:gpt-realtime-2.1",
            Provider = "azure",
            ProviderModel = "gpt-realtime-2.1",
            Availability = new() { Configured = true },
            DefaultVoice = "alloy",
            Voices = [new() { Id = "alloy" }]
        };
        var catalog = new VoiceCatalogDto { Models = [openAi, realtime, azure] };
        string? savedModel = null;
        using var page = Create(queue, catalog, savedModel: () => savedModel);

        async Task RefreshAsync()
        {
            var pending = page.LoadRealtimeProvidersAsync();
            Drain(queue);
            await pending.WaitAsync(TimeSpan.FromSeconds(2));
            Drain(queue);
        }

        await RefreshAsync();
        Assert.Same(openAi, page.SelectedVoiceModel);
        page.SelectedRealtimeProvider = page.RealtimeProviders.Single(provider => provider.Name == "azure");
        Drain(queue);
        Assert.Same(realtime, page.SelectedVoiceModel);
        page.SelectedVoiceModel = azure;
        Drain(queue);

        await RefreshAsync();
        Assert.Same(azure, page.SelectedVoiceModel);
        Assert.Equal("marin", page.SelectedRealtimeVoice?.Id);
        Assert.DoesNotContain(openAi, page.AvailableVoiceModels);

        // The same Voice Chat instance is reused when returning from Settings.
        savedModel = realtime.Id;
        await RefreshAsync();
        Assert.Same(realtime, page.SelectedVoiceModel);
        Assert.Equal("alloy", page.SelectedRealtimeVoice?.Id);

        savedModel = azure.Id;
        await RefreshAsync();
        Assert.Same(azure, page.SelectedVoiceModel);

        azure.ProtocolVersion = 2;
        await RefreshAsync();
        Assert.Same(realtime, Assert.Single(page.AvailableVoiceModels));
        Assert.Same(realtime, page.SelectedVoiceModel);
        Assert.Equal("alloy", page.SelectedRealtimeVoice?.Id);
    }

    [Fact]
    public void LiveOnlyProviderUsesModelScopedVoicesAndHonorsAllowedDelegation()
    {
        var live = new VoiceModelDto
        {
            Id = "google:gemini-live-1",
            Provider = "google",
            ProviderModel = "gemini-live-1",
            Runtime = "live",
            ProtocolVersion = 1,
            WebsocketRoute = "/live",
            DefaultVoice = "Kore",
            Voices = [new() { Id = "Kore" }],
            DefaultDelegationMode = "responses",
            Capabilities = new() { DelegatedWork = true, DelegationModes = ["client"] },
            Availability = new() { Configured = true }
        };
        var models = RealtimeProviderSelection.AvailableModels(new() { Models = [live, new() { Provider = "disabled" }] });
        var provider = Assert.Single(RealtimeProviderSelection.ForCalls(null, models));

        Assert.Same(live, RealtimeProviderSelection.SelectModel(models, provider, null));
        Assert.Equal("Kore", RealtimeProviderSelection.SelectVoice(provider, "marin")?.Id);
        Assert.Equal("client", RealtimeProviderSelection.DelegationMode(live));

        live.Capabilities.DelegationModes = null;
        Assert.Equal("responses", RealtimeProviderSelection.DelegationMode(live));
        live.Capabilities.DelegatedWork = false;
        Assert.Null(RealtimeProviderSelection.DelegationMode(live));

        var legacy = new RealtimeProviderInfoDto { Name = "google", Enabled = true, DefaultModel = "legacy" };
        var combined = RealtimeProviderSelection.ForCalls(new() { Providers = [legacy] }, models);
        Assert.Same(legacy, Assert.Single(combined));
        Assert.Same(live, RealtimeProviderSelection.SelectModel(models, legacy, live.Id));
    }

    [Fact]
    public void SwitchingProvidersScopesThePickerAndReplacesTheModelAndVoice()
    {
        var queue = new Queue<Action>();
        var page = Create(queue);
        var legacy = Catalog(new RealtimeVoiceInfoDto { Id = "marin" });
        var live = new VoiceModelDto
        {
            Id = "google:gemini-live-duplex-1",
            ProviderModel = "gemini-live-duplex-1",
            Provider = "google",
            Runtime = "live",
            ProtocolVersion = 1,
            WebsocketRoute = "/live",
            Availability = new() { Configured = true },
            DefaultVoice = "Fola",
            Voices = [new() { Id = "Fola" }]
        };

        page.VoiceModels.Add(legacy);
        page.VoiceModels.Add(live);
        page.RealtimeProviders = new(RealtimeProviderSelection.ForCalls(null, page.VoiceModels));
        page.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(page.AvailableVoiceModels))
                page.SelectedVoiceModel = null;
        };

        foreach (var model in new[] { legacy, live, legacy })
        {
            page.SelectedRealtimeProvider = page.RealtimeProviders.Single(provider => provider.Name == model.Provider);
            Drain(queue);

            Assert.Same(model, Assert.Single(page.AvailableVoiceModels));
            Assert.Same(model, page.SelectedVoiceModel);
            Assert.Equal(model.DefaultVoice, page.SelectedRealtimeVoice?.Id);
        }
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
        Availability = new() { Configured = true },
        DefaultVoice = voice.Id,
        Voices = [voice]
    };

    private static VoiceChatViewModel Create(Queue<Action> queue, VoiceCatalogDto? catalog = null,
        Func<Task<VoiceCatalogDto>>? load = null, Func<string?>? savedModel = null, Action<string>? saveModel = null)
    {
        object Stub(Type contract)
        {
            var proxy = DispatchProxy.Create(contract, typeof(ChatImageDraftSettingsTests.InterfaceStub));
            ((ChatImageDraftSettingsTests.InterfaceStub)proxy).Handler = (method, args) =>
            {
                if (method.Name == "Get" && args?[0] is UserSettings.RealtimeModel)
                    return savedModel?.Invoke();

                if (method.Name == "Set" && args?[0] is UserSettings.RealtimeModel && args[1] is string model)
                    saveModel?.Invoke(model);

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
