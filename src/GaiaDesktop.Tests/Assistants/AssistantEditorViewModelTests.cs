using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Assistants;
using Gaia.Sdk.Contracts.Models.Tools;
using GaiaDesktop.Shared.Services.Assistants;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.ViewModels.Dialogs;

namespace GaiaDesktop.Tests;

public sealed class AssistantEditorViewModelTests
{
    [Fact]
    public async Task ToolCatalog_LoadingStateIsVisibleUntilCatalogCompletes()
    {
        var service = new DeferredToolService();
        var viewModel = new GaiaDesktop.Shared.ViewModels.Assistants.AssistantToolSelectionViewModel(
            service,
            new NullLogger());

        var loadTask = viewModel.LoadAsync([]);

        Assert.True(viewModel.IsLoading);
        Assert.Equal("Loading tools…", viewModel.SummaryText);

        service.Complete(CreateToolsResponse());
        await loadTask;

        Assert.False(viewModel.IsLoading);
        Assert.Equal("No tools selected", viewModel.SummaryText);
    }

    [Fact]
    public async Task EditInitialization_LoadsCatalogAndPreservesAssignedModel()
    {
        var assistant = CreateAssistant(model: "openai/gpt-5.6-terra");
        var viewModel = CreateEditViewModel(
            new FakeAssistantService(),
            ["openai/gpt-5.6-sol", "openai/gpt-5.6-terra"]);

        await viewModel.InitializeAsync(assistant);

        Assert.Equal(["openai/gpt-5.6-sol", "openai/gpt-5.6-terra"], viewModel.Models);
        Assert.Equal("openai/gpt-5.6-terra", viewModel.CurrentAssistant?.Model);
    }

    [Fact]
    public void EditPreparation_ExposesAssignedModelBeforeCatalogLoads()
    {
        var assistant = CreateAssistant(model: "openai/gpt-5.6-terra");
        var viewModel = CreateEditViewModel(new FakeAssistantService(), []);

        viewModel.Prepare(assistant);

        Assert.Equal("openai/gpt-5.6-terra", viewModel.SelectedModel);
        Assert.Equal(["openai/gpt-5.6-terra"], viewModel.Models);
    }

    [Fact]
    public async Task EditInitialization_PreservesAssignedModelMissingFromCatalog()
    {
        var assistant = CreateAssistant(model: "openai/retired-model");
        var viewModel = CreateEditViewModel(
            new FakeAssistantService(),
            ["openai/gpt-5.6-terra"]);

        await viewModel.InitializeAsync(assistant);

        Assert.Equal(["openai/retired-model", "openai/gpt-5.6-terra"], viewModel.Models);
        Assert.Equal("openai/retired-model", viewModel.CurrentAssistant?.Model);
    }

    [Fact]
    public async Task EditInitialization_LoadsExistingToolsAndSaveUpdatesBackend()
    {
        var assistant = CreateAssistant(tools: [new AssistantToolReference { Name = "get_repo_issues" }]);
        var assistantService = new FakeAssistantService { UpdatedResult = assistant };
        var viewModel = CreateEditViewModel(assistantService, [assistant.Model]);

        await viewModel.InitializeAsync(assistant);
        var weather = viewModel.ToolSelection.VisibleGroups
            .SelectMany(group => group.Functions)
            .Single(function => function.FunctionName == "get_weather");
        weather.IsSelected = true;

        var saved = await viewModel.SaveAsync();

        Assert.True(saved);
        Assert.NotNull(assistantService.UpdatedParams);
        Assert.Equal(
            ["get_repo_issues", "get_weather"],
            assistantService.UpdatedParams.Tools?.Select(tool => tool.Name));
    }

    [Fact]
    public async Task CreateInitialization_LoadsModelsAndToolsAndCreatesThroughGaia()
    {
        var created = CreateAssistant();
        var assistantService = new FakeAssistantService { CreatedResult = created };
        var events = new TestEventAggregator();
        var viewModel = new AssistantDialogViewModel(
            assistantService,
            events,
            new StubModelManagerService(["openai/gpt-5.6-terra"]),
            new FakeToolService(CreateToolsResponse()),
            new NullLogger());
        viewModel.Name = "Researcher";
        viewModel.Instructions = "Research carefully.";

        await viewModel.InitializeAsync();
        viewModel.ToolSelection.VisibleGroups
            .SelectMany(group => group.Functions)
            .Single(function => function.FunctionName == "get_repo_issues")
            .IsSelected = true;
        var saved = await viewModel.CreateAssistantAsync();

        Assert.True(saved);
        Assert.Equal("openai/gpt-5.6-terra", viewModel.SelectedModel);
        Assert.Equal("openai/gpt-5.6-terra", assistantService.CreatedParams?.Model);
        Assert.Equal("get_repo_issues", Assert.Single(assistantService.CreatedParams?.Tools ?? []).Name);
        Assert.False(assistantService.CreatedParams?.Delegation?.Enabled);
        Assert.Same(created, events.LastCreatedAssistant);
    }

    [Fact]
    public async Task EditDelegation_LoadsOptInAndSavesExplicitOptOut()
    {
        var assistant = CreateAssistant();
        assistant.Delegation = new() { Enabled = true };
        var service = new FakeAssistantService { UpdatedResult = assistant };
        var viewModel = CreateEditViewModel(service, [assistant.Model]);
        await viewModel.InitializeAsync(assistant);
        Assert.True(viewModel.DelegationEnabled);
        viewModel.DelegationEnabled = false;
        Assert.True(await viewModel.SaveAsync());
        Assert.False(service.UpdatedParams?.Delegation?.Enabled);
    }

    private static EditAssistantDialogViewModel CreateEditViewModel(
        FakeAssistantService assistantService,
        List<string> models)
    {
        return new EditAssistantDialogViewModel(
            assistantService,
            new StubModelManagerService(models),
            new FakeToolService(CreateToolsResponse()),
            new NullLogger());
    }

    private static Assistant CreateAssistant(
        string model = "openai/gpt-5.6-terra",
        List<AssistantToolReference>? tools = null)
    {
        return new Assistant
        {
            Id = "fc04a5e6-d475-4771-8ad8-0fe9483e081f",
            Name = "Test assistant",
            Description = "Test",
            Model = model,
            Instructions = "Be helpful.",
            Tools = tools ?? [],
        };
    }

    private static ToolsResponse CreateToolsResponse()
    {
        return new ToolsResponse
        {
            TotalResults = 2,
            Tools =
            [
                new ToolInfo
                {
                    Id = "github",
                    Provider = "github",
                    Description = "GitHub tool",
                    Functions =
                    [
                        new FunctionToolSchema
                        {
                            Name = "get_repo_issues",
                            Description = "Get repository issues",
                        },
                    ],
                },
                new ToolInfo
                {
                    Id = "weather",
                    Provider = "weather",
                    Description = "Weather tool",
                    Functions =
                    [
                        new FunctionToolSchema
                        {
                            Name = "get_weather",
                            Description = "Get current weather",
                        },
                    ],
                },
            ],
        };
    }

    private sealed class FakeAssistantService : IAssistantService
    {
        public Assistant? CreatedResult { get; init; }
        public Assistant? UpdatedResult { get; init; }
        public CreateAssistantParams? CreatedParams { get; private set; }
        public UpdateAssistantParams? UpdatedParams { get; private set; }

        public Task<List<Assistant>> GetAssistantsAsync() => Task.FromResult(new List<Assistant>());

        public Task<Assistant?> CreateAssistantAsync(CreateAssistantParams assistantParams)
        {
            CreatedParams = assistantParams;
            return Task.FromResult(CreatedResult);
        }

        public Task<Assistant?> UpdateAssistantAsync(string assistantId, UpdateAssistantParams assistantParams)
        {
            UpdatedParams = assistantParams;
            return Task.FromResult(UpdatedResult);
        }

        public Task<bool> DeleteAssistantAsync(string assistantId) => Task.FromResult(true);
    }

    private sealed class StubModelManagerService(List<string> models) : IModelManagerService
    {
        public string DefaultModel => models.FirstOrDefault() ?? string.Empty;
        public Gaia.Sdk.Contracts.Models.Model.ModelInfo? FindModel(string modelId) =>
            models.Contains(modelId) ? new() { Id = modelId } : null;
        public Task RefreshDynamicModelsAsync() => Task.CompletedTask;
        public Task<List<string>> FetchModelsFromApi() => Task.FromResult(models);
        public Task<List<string>> FetchImageModelsFromApi() => Task.FromResult(new List<string>());
        public bool SupportsInput(string modelId, string modality) => false;
    }

    private sealed class FakeToolService(ToolsResponse? response) : IToolService
    {
        public Task<ToolsResponse?> ListToolsAsync() => Task.FromResult(response);
        public Task<int> GetToolCountAsync() => Task.FromResult(response?.TotalResults ?? 0);
    }

    private sealed class DeferredToolService : IToolService
    {
        private readonly TaskCompletionSource<ToolsResponse?> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ToolsResponse?> ListToolsAsync() => _completion.Task;

        public Task<int> GetToolCountAsync() => Task.FromResult(0);

        public void Complete(ToolsResponse response) => _completion.SetResult(response);
    }

    private sealed class TestEventAggregator : IEventAggregator
    {
        public Assistant? LastCreatedAssistant { get; private set; }

        public event EventHandler<MessageReceivedEvent>? ChatMessageReceived;
        public event EventHandler<AssistantCreatedEvent>? AssistantCreated;
        public event EventHandler<NotificationRaisedEvent>? NotificationRaised;
        public event EventHandler<ChatUpdatedEvent>? ChatUpdated;
        public event EventHandler<ConversationDeletedEvent>? ConversationDeleted;
        public event EventHandler<ImageGeneratedEvent>? ImageGenerated;
        public event EventHandler<LogoutRequestedEvent>? LogoutRequested;
        public event EventHandler<OAuthCallbackReceivedEvent>? OAuthCallbackReceived;

        public void PublishMessageReceived(MessageReceivedEvent message) => ChatMessageReceived?.Invoke(this, message);
        public void PublishNewAssistantCreated(AssistantCreatedEvent assistantCreatedEvent)
        {
            LastCreatedAssistant = assistantCreatedEvent.Assistant;
            AssistantCreated?.Invoke(this, assistantCreatedEvent);
        }
        public void PublishNotificationRaised(NotificationRaisedEvent notificationRaisedEvent) => NotificationRaised?.Invoke(this, notificationRaisedEvent);
        public void PublishChatUpdated(ChatUpdatedEvent chatUpdatedEvent) => ChatUpdated?.Invoke(this, chatUpdatedEvent);
        public void PublishConversationDeleted(ConversationDeletedEvent conversationDeletedEvent) => ConversationDeleted?.Invoke(this, conversationDeletedEvent);
        public void PublishImageGenerated(ImageGeneratedEvent imageGeneratedEvent) => ImageGenerated?.Invoke(this, imageGeneratedEvent);
        public void PublishLogoutRequested(LogoutRequestedEvent logoutRequestedEvent) => LogoutRequested?.Invoke(this, logoutRequestedEvent);
        public void PublishOAuthCallbackReceived(OAuthCallbackReceivedEvent oauthCallbackReceivedEvent) => OAuthCallbackReceived?.Invoke(this, oauthCallbackReceivedEvent);
    }

    private sealed class NullLogger : ILoggerService
    {
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
        public void Error(Exception ex, string message) { }
        public void Fatal(string message) { }
        public void Fatal(Exception ex, string message) { }
    }
}
