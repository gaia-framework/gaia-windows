using Gaia.Sdk.Core;
using GaiaDesktop.Services.Prompts;
using GaiaDesktop.Shared.Dto;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using Gaia.Sdk.Contracts.Models.Assistants;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;
using GaiaDesktop.Shared.Models.Prompts;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Prompts.Api;
using GaiaDesktop.Shared.Models.Settings;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Prompts;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.Shared.ViewModels.Prompts;
using Newtonsoft.Json;
using System.Net;

namespace GaiaDesktop.Tests;

public sealed class PromptTemplateVariableTests
{
    [Fact]
    public void Rename_OnlyChangesMatchingPlaceholdersIncludingUnicodeWhitespace()
    {
        const string input = "{{x}}{{ x }} {{\u2002x\u00a0}} {{X}} {{xx}} {{ x y }} {x} {{x";
        const string expected = "{{new_1}}{{new_1}} {{new_1}} {{X}} {{xx}} {{ x y }} {x} {{x";

        Assert.Equal(expected, PromptTemplate.RenameVariableInTemplate(input, " x ", " new_1 "));
        Assert.Equal(input, PromptTemplate.RenameVariableInTemplate(input, "x", "bad-name"));
    }

    [Fact]
    public void LongVariableName_RoundTripsAndRenamesWithoutBuildingADynamicPattern()
    {
        var name = new string('x', 4096);
        var template = "{{" + name + "}}";

        Assert.Equal(template, PromptTemplate.Reconstruct(PromptTemplate.Parse(template)));
        Assert.Equal("{{y}}", PromptTemplate.RenameVariableInTemplate(template, name, "y"));
    }

    [Fact]
    public void Render_PreservesFirstAppearanceOrderAndReplacesEverySupportedVariableForm()
    {
        var content = new[]
        {
            PromptContentPiece.TextPiece("Act like {{animal}} and greet "),
            PromptContentPiece.VariablePiece("name"),
            PromptContentPiece.TextPiece(" as {{animal}}."),
            PromptContentPiece.VariablePiece("name"),
        };
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["animal"] = "otter",
            ["name"] = "  River  ",
        };

        var result = PromptTemplate.Render(content, values);

        Assert.Equal(["animal", "name"], PromptTemplate.ExtractVariables(content));
        Assert.True(result.IsComplete);
        Assert.Empty(result.MissingVariables);
        Assert.Equal("Act like otter and greet   River   as otter.  River  ", result.Text);
    }

    [Fact]
    public void Render_ReportsWhitespaceAndMissingValuesWithoutSilentlyRemovingPlaceholders()
    {
        var content = new[]
        {
            PromptContentPiece.TextPiece("{{first}} / "),
            PromptContentPiece.VariablePiece("second"),
        };
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["first"] = "   ",
        };

        var result = PromptTemplate.Render(content, values);

        Assert.False(result.IsComplete);
        Assert.Equal(["first", "second"], result.MissingVariables);
        Assert.Equal("{{first}} / {{second}}", result.Text);
    }

    [Fact]
    public void VariableEditor_RestoresMatchingValuesAndUpdatesResolvedPreview()
    {
        var editor = new PromptVariableEditorViewModel();
        editor.Load(
            "Animal",
            [PromptContentPiece.TextPiece("Act like "), PromptContentPiece.VariablePiece("animal")],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["animal"] = "fox" });

        Assert.True(editor.HasVariables);
        Assert.True(editor.IsComplete);
        Assert.Equal("Act like fox", editor.Preview);

        editor.Variables[0].Value = " ";
        Assert.False(editor.IsComplete);
        Assert.Equal("Act like {{animal}}", editor.Preview);

        editor.Variables[0].Value = "owl";
        Assert.True(editor.IsComplete);
        Assert.Equal("Act like owl", editor.Preview);
    }

    [Fact]
    public void VariableEditor_SwitchingTemplatesDoesNotCarryUnrelatedValues()
    {
        var editor = new PromptVariableEditorViewModel();
        editor.Load(
            "Animal",
            [PromptContentPiece.TextPiece("Act like {{animal}}")],
            new Dictionary<string, string>(StringComparer.Ordinal) { ["animal"] = "fox\nwith a hat" });

        Assert.Equal("Act like fox\nwith a hat", editor.Preview);

        editor.Load("Audience", [PromptContentPiece.VariablePiece("audience")]);

        Assert.False(editor.IsComplete);
        Assert.Equal("", editor.Variables[0].Value);
        Assert.Equal("{{audience}}", editor.Preview);
    }

    [Fact]
    public async Task DefaultResolver_ResolvesLatestTemplateAndDropsRemovedSavedVariables()
    {
        var settings = new TestSettings();
        var prompts = new TestPromptsService(CreatePrompt(
            "Animal",
            [PromptContentPiece.TextPiece("Act like "), PromptContentPiece.VariablePiece("animal")]));
        var resolver = new DefaultPromptResolver(settings, prompts, new NullLogger());
        resolver.SaveConfiguration(
            "prompt-id",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["animal"] = "otter",
                ["removed"] = "stale",
            });

        var result = await resolver.ResolveAsync();

        Assert.Equal(DefaultPromptResolutionStatus.Resolved, result.Status);
        Assert.Equal("Act like otter", result.Instructions);
        Assert.Equal(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["animal"] = "otter" },
            resolver.GetConfiguredVariables());
    }

    [Fact]
    public async Task DefaultResolver_LegacyVariablePromptRequiresValuesAndNeverReturnsTemplateText()
    {
        var settings = new TestSettings();
        settings.Set(UserSettings.DefaultPromptId, "prompt-id");
        var resolver = new DefaultPromptResolver(
            settings,
            new TestPromptsService(CreatePrompt(
                "Animal",
                [PromptContentPiece.TextPiece("Act like "), PromptContentPiece.VariablePiece("animal")])),
            new NullLogger());

        var result = await resolver.ResolveAsync();

        Assert.Equal(DefaultPromptResolutionStatus.MissingVariables, result.Status);
        Assert.Null(result.Instructions);
        Assert.Equal(["animal"], result.MissingVariables);
        Assert.Equal("prompt-id", resolver.ConfiguredPromptId);
    }

    [Fact]
    public async Task DefaultResolver_ClearsConfirmedDeletionButPreservesTransientFailure()
    {
        var deletedSettings = new TestSettings();
        deletedSettings.Set(UserSettings.DefaultPromptId, "prompt-id");
        var deletedResolver = new DefaultPromptResolver(
            deletedSettings,
            new TestPromptsService(new GaiaApiException("missing", HttpStatusCode.NotFound)),
            new NullLogger());

        var deleted = await deletedResolver.ResolveAsync();

        Assert.Equal(DefaultPromptResolutionStatus.Deleted, deleted.Status);
        Assert.Null(deletedResolver.ConfiguredPromptId);

        var unavailableSettings = new TestSettings();
        unavailableSettings.Set(UserSettings.DefaultPromptId, "prompt-id");
        var unavailableResolver = new DefaultPromptResolver(
            unavailableSettings,
            new TestPromptsService(new HttpRequestException("offline")),
            new NullLogger());

        var unavailable = await unavailableResolver.ResolveAsync();

        Assert.Equal(DefaultPromptResolutionStatus.Unavailable, unavailable.Status);
        Assert.Equal("prompt-id", unavailableResolver.ConfiguredPromptId);
    }

    [Fact]
    public async Task StartChatFromPrompt_OnlyNavigatesWithFullyResolvedInstructions()
    {
        var navigation = new RecordingNavigationService();
        var notifications = new RecordingNotificationService();
        var viewModel = new PromptsPageViewModel(
            notifications,
            navigation,
            new NullLogger(),
            new TestPromptsService(CreatePrompt("unused", [])));
        var prompt = new PromptCardViewModel(CreatePrompt(
            "Animal",
            [PromptContentPiece.TextPiece("Act like "), PromptContentPiece.VariablePiece("animal")]));

        await viewModel.StartChatFromPromptAsync(prompt, new Dictionary<string, string>());
        Assert.Null(navigation.Parameter);
        Assert.NotEmpty(notifications.Messages);

        await viewModel.StartChatFromPromptAsync(
            prompt,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["animal"] = "fox" });

        var parameter = Assert.IsType<PromptDto>(navigation.Parameter);
        Assert.Equal("Act like fox", parameter.Content);
    }

    [Fact]
    public async Task NewChatDialog_ResolvesDefaultOnceButKeepsExplicitInstructionsAuthoritative()
    {
        var conversations = new RecordingConversationService();
        var resolver = new StubDefaultPromptResolver(new DefaultPromptResolution(
            DefaultPromptResolutionStatus.Resolved,
            "Resolved default"));
        var viewModel = new NewChatDialogViewModel(
            new RecordingNotificationService(),
            new RecordingNavigationService(),
            new StubModelManagerService(),
            conversations,
            new StubAssistantService(),
            resolver)
        {
            Title = "Default chat",
            SelectedModel = "openai/test",
        };

        await viewModel.CreateChat();

        Assert.Equal("Resolved default", conversations.LastCreateParameters?.Instructions);
        Assert.Equal(1, resolver.ResolveCallCount);

        viewModel.Title = "Explicit chat";
        viewModel.Instructions = "Conversation-specific instructions";
        await viewModel.CreateChat();

        Assert.Equal("Conversation-specific instructions", conversations.LastCreateParameters?.Instructions);
        Assert.Equal(1, resolver.ResolveCallCount);
    }

    private static ApiPrompt CreatePrompt(string name, List<PromptContentPiece> content) => new()
    {
        Id = "prompt-id",
        Name = name,
        Content = content,
        CreatedAt = DateTimeOffset.Parse("2026-08-20T12:00:00Z", global::System.Globalization.CultureInfo.InvariantCulture),
        UpdatedAt = DateTimeOffset.Parse("2026-08-20T12:00:00Z", global::System.Globalization.CultureInfo.InvariantCulture),
    };

    private sealed class TestPromptsService : IPromptsService
    {
        private readonly ApiPrompt? _prompt;
        private readonly Exception? _exception;

        public TestPromptsService(ApiPrompt prompt) => _prompt = prompt;
        public TestPromptsService(Exception exception) => _exception = exception;

        public Task<IReadOnlyList<ApiPrompt>> ListPromptsAsync() =>
            Task.FromResult<IReadOnlyList<ApiPrompt>>(_prompt == null ? [] : [_prompt]);

        public Task<ApiPrompt> GetPromptAsync(string promptId) =>
            _exception == null
                ? Task.FromResult(_prompt ?? throw new InvalidOperationException("No prompt configured."))
                : Task.FromException<ApiPrompt>(_exception);

        public Task<ApiPrompt> CreatePromptAsync(CreatePromptRequest request) => throw new NotSupportedException();
        public Task<ApiPrompt> UpdatePromptAsync(string promptId, UpdatePromptRequest request) => throw new NotSupportedException();
        public Task DeletePromptAsync(string promptId) => throw new NotSupportedException();
    }

    private sealed class TestSettings : IUserSettingsService
    {
        private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

        public event EventHandler<string>? SettingChanged;

        public void Set<T>(string settingKey, T value)
        {
            _values[settingKey] = value;
            SettingChanged?.Invoke(this, settingKey);
        }

        public T? Get<T>(string settingKey) =>
            _values.TryGetValue(settingKey, out var value) && value is T typed
                ? typed
                : UserSettings.Defaults.TryGetValue(settingKey, out var fallback) && fallback is T typedFallback
                    ? typedFallback
                    : default;

        public T Get<T>(string settingKey, T defaultOverride) => Get<T>(settingKey) ?? defaultOverride;
        public T? GetAndDeserialize<T>(string settingKey, JsonSerializerSettings jsonSerializerSettings) => default;
        public void SetAndSerialize<T>(string settingKey, T value, JsonSerializerSettings jsonSerializerSettings) => Set(settingKey, value);
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public object? MainFrame { get; set; }
        public object? Parameter { get; private set; }

        public void NavigateTo(Type type) { }
        public void NavigateTo(Type type, object? parameter) => Parameter = parameter;
        public void NavigateTo(NavigationPageKeys pageKey) { }
        public void NavigateTo(NavigationPageKeys pageKey, object? parameter) => Parameter = parameter;
        public void NavigateToDefaultView() { }
        public void NavigateToSettings() { }
        public void NavigateBack() { }
    }

    private sealed class RecordingNotificationService : IInAppNotificationService
    {
        public List<string> Messages { get; } = [];
        public void Display(string message, int duration = 3000) => Messages.Add(message);
    }

    private sealed class StubDefaultPromptResolver(DefaultPromptResolution resolution) : IDefaultPromptResolver
    {
        public int ResolveCallCount { get; private set; }
        public string? ConfiguredPromptId => null;
        public IReadOnlyDictionary<string, string> GetConfiguredVariables() => new Dictionary<string, string>();
        public void SaveConfiguration(string promptId, IReadOnlyDictionary<string, string> variables) { }
        public void ClearConfiguration() { }
        public Task<DefaultPromptResolution> ResolveAsync()
        {
            ResolveCallCount++;
            return Task.FromResult(resolution);
        }
    }

    private sealed class StubModelManagerService : IModelManagerService
    {
        public string DefaultModel => "openai/test";
        public Gaia.Sdk.Contracts.Models.Model.ModelInfo? FindModel(string modelId) =>
            modelId == DefaultModel ? new() { Id = modelId } : null;
        public Task RefreshDynamicModelsAsync() => Task.CompletedTask;
        public Task<List<string>> FetchModelsFromApi() => Task.FromResult<List<string>>([DefaultModel]);
        public Task<List<string>> FetchImageModelsFromApi() => Task.FromResult<List<string>>([]);
        public bool SupportsInput(string modelId, string modality) => false;
    }

    private sealed class StubAssistantService : IAssistantService
    {
        public Task<List<Assistant>> GetAssistantsAsync() => Task.FromResult<List<Assistant>>([]);
        public Task<Assistant?> CreateAssistantAsync(CreateAssistantParams assistantParams) => throw new NotSupportedException();
        public Task<Assistant?> UpdateAssistantAsync(string assistantId, UpdateAssistantParams assistantParams) => throw new NotSupportedException();
        public Task<bool> DeleteAssistantAsync(string assistantId) => throw new NotSupportedException();
    }

    private sealed class RecordingConversationService : IConversationService
    {
        public long UserEventCursor => 0;
        public CreateConversationParams? LastCreateParameters { get; private set; }

        public Task<Conversation?> CreateConversationAsync(CreateConversationParams parameters)
        {
            LastCreateParameters = parameters;
            return Task.FromResult<Conversation?>(new Conversation
            {
                Id = Guid.NewGuid().ToString(),
                Title = parameters.Title,
                Model = parameters.Model ?? string.Empty,
            });
        }

        public Task EnsureHydratedCursorAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<List<Conversation>> GetConversationsAsync(ConversationsFilter? filter = null) => throw new NotSupportedException();
        public Task<ConversationRecallPreference> GetRecallPreferenceAsync() => throw new NotSupportedException();
        public Task<ConversationRecallPreference> UpdateRecallPreferenceAsync(bool enabled) => throw new NotSupportedException();
        public Task<List<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, bool includeIntermediate = false) => throw new NotSupportedException();
        public Task<bool> UpdateConversationAsync(UpdateConversationParams parameters) => throw new NotSupportedException();
        public Task<Conversation?> GetConversationByIdAsync(string conversationId) => throw new NotSupportedException();
        public Task<long?> MarkConversationReadAsync(string conversationId, long? readThroughSequence = null) => throw new NotSupportedException();
        public Task<bool> DeleteConversationAsync(string conversationId) => throw new NotSupportedException();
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
