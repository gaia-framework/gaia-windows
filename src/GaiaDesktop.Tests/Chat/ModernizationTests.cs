using System.Text.Json;
using Gaia.Sdk.Core;
using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Services.Audio;
using Gaia.Sdk.Contracts.Dto.Auth;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;
using Gaia.Sdk.Contracts.Models.Memories;
using Gaia.Sdk.Contracts.Models.Prompts.Api;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Memories;
using GaiaDesktop.Shared.ViewModels;
using GaiaDesktop.Shared.ViewModels.Settings;

namespace GaiaDesktop.Tests;

public sealed class ModernizationTests
{
    [Fact]
    public void Conversation_AssistantLabelDistinguishesStandardResolvedAndUnavailableChats()
    {
        var standard = ConversationViewModel.FromConversation(CreateConversation(null));
        var resolved = ConversationViewModel.FromConversation(CreateConversation("assistant-id"), "Research assistant");
        var unavailable = ConversationViewModel.FromConversation(CreateConversation("missing-assistant-id"));

        Assert.Equal(string.Empty, standard.AssistantName);
        Assert.Equal("Research assistant", resolved.AssistantName);
        Assert.Equal("Unavailable assistant", unavailable.AssistantName);
    }

    [Fact]
    public void ChatMessage_AwaitingResponseRaisesPropertyChange()
    {
        var viewModel = new ChatMessageViewModel();
        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.IsAwaitingResponse = true;
        viewModel.IsAwaitingResponse = false;

        Assert.Equal(2, changedProperties.Count(name => name == nameof(ChatMessageViewModel.IsAwaitingResponse)));
        Assert.Contains(nameof(ChatMessageViewModel.CanShowTextActions), changedProperties);
        Assert.Contains(nameof(ChatMessageViewModel.CanReadAloud), changedProperties);
        Assert.False(viewModel.IsAwaitingResponse);
    }

    [Fact]
    public void PromptCard_UpdateRaisesPrimaryAndDependentNotifications()
    {
        var viewModel = new PromptCardViewModel(CreatePrompt("Original", []));
        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        viewModel.Update(CreatePrompt(
            "Updated",
            [PromptContentPiece.TextPiece("Hello "), PromptContentPiece.VariablePiece("name")]));

        Assert.Contains(nameof(PromptCardViewModel.Name), changedProperties);
        Assert.Contains(nameof(PromptCardViewModel.TemplatePreview), changedProperties);
        Assert.Contains(nameof(PromptCardViewModel.HasVariables), changedProperties);
        Assert.Contains(nameof(PromptCardViewModel.CreatedAtLabel), changedProperties);
        Assert.Equal("Hello {{name}}", viewModel.TemplatePreview);
    }

    [Fact]
    public async Task AsyncRelayCommand_InvalidatesCanExecuteWhileRefreshIsRunning()
    {
        var memoryService = new BlockingMemoryService();
        using var viewModel = new MemorySettingsViewModel(
            memoryService,
            new UnusedConversationService(),
            new NullLogger());
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(viewModel.RefreshCommand);

        Assert.True(command.CanExecute(null));
        var execution = command.ExecuteAsync(null);
        await memoryService.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(command.CanExecute(null));

        memoryService.Complete(new MemoryPage());
        await execution;
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task MemoryManagerNotifiesEmptyStateWhenAnEmptyPageFinishesLoading()
    {
        var service = new BlockingMemoryService();
        using var model = new MemorySettingsViewModel(service, new UnusedConversationService(), new NullLogger());
        var emptyStates = new List<bool>();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.IsEmpty)) emptyStates.Add(model.IsEmpty);
        };

        var loading = model.RefreshAsync();
        service.Complete(new MemoryPage());
        await loading;

        Assert.Contains(false, emptyStates);
        Assert.True(emptyStates.Last());
        Assert.Equal("No saved memories yet.", model.EmptyMessage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingMemoryManagerIgnoresLateListAndSummaryFailures(bool summary)
    {
        var service = new BlockingMemoryService();
        using var model = new MemorySettingsViewModel(service, new UnusedConversationService(), new NullLogger());
        var loading = summary ? model.LoadSummaryAsync() : model.RefreshAsync();

        model.CancelPendingRequests();
        service.Fail();
        await loading;

        Assert.False(model.HasError);
        Assert.False(model.HasSummaryError);
        Assert.False(model.IsBusy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposedMemorySettingsIgnoreLateResultsWithoutInterruptingSessionRenewal(bool summary)
    {
        var service = new BlockingMemoryService();
        using var model = new MemorySettingsViewModel(service, new UnusedConversationService(), new NullLogger());
        var loading = summary ? model.LoadSummaryAsync() : model.RefreshAsync();
        await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        model.Dispose();
        service.Complete(new MemoryPage { Memories = [new MemoryItem { Content = "Stale" }], Total = 5 });
        await loading;

        Assert.False(service.RequestToken.CanBeCanceled);
        Assert.Empty(model.Memories);
        Assert.Equal(0, model.AllTotal);
        Assert.False(model.HasError);
    }

    [Fact]
    public async Task ReplacingTheSearchImmediatelyInvalidatesThePreviousPage()
    {
        var service = new BlockingMemoryService();
        using var model = new MemorySettingsViewModel(service, new UnusedConversationService(), new NullLogger());
        var loading = model.RefreshAsync();
        model.SearchText = "new query";

        service.Complete(new MemoryPage { Memories = [new MemoryItem { Content = "Stale result" }], Total = 1 });
        await loading;

        Assert.True(model.IsBusy);
        Assert.Empty(model.Memories);
        model.CancelPendingRequests();
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task FailedSearchDiscardsTheOldPageAndAllowsANewSearch()
    {
        var service = new BlockingMemoryService
        {
            UnfilteredPage = new MemoryPage
            {
                Memories = [new MemoryItem { Content = "Previous row" }],
                NextCursor = "earlier",
                Total = 51
            }
        };
        using var model = new MemorySettingsViewModel(service, new UnusedConversationService(), new NullLogger());
        await model.RefreshAsync();
        Assert.True(model.LoadMoreCommand.CanExecute(null));

        model.SearchText = "unavailable";
        var search = model.RefreshAsync();
        service.Fail();
        await search;

        Assert.True(model.HasError);
        Assert.False(model.IsBusy);
        Assert.False(model.IsEmpty);
        Assert.Empty(model.Memories);
        Assert.Empty(model.CountLabel);
        Assert.Equal(0, model.Total);
        Assert.Equal(51, model.AllTotal);
        Assert.False(model.HasMore);
        Assert.False(model.LoadMoreCommand.CanExecute(null));

        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.IsBusy) && !model.IsBusy) completed.TrySetResult();
        };
        model.SearchText = string.Empty;
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(model.HasError);
        Assert.True(model.RefreshCommand.CanExecute(null));
        Assert.True(model.LoadMoreCommand.CanExecute(null));
        Assert.Equal("51 saved", model.CountLabel);
        Assert.Single(model.Memories);
    }

    [Fact]
    public void Dtos_DefaultMissingOptionalResponsesAndRejectMissingRequiredRequests()
    {
        var response = JsonSerializer.Deserialize<AuthResponseDto>("{}");

        Assert.NotNull(response);
        Assert.Equal(string.Empty, response.AccessToken);
        Assert.Equal(string.Empty, response.RefreshToken);
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<CreateConversationParams>("{\"model\":\"gpt-test\"}"));
    }

    [Fact]
    public void CreateRunRequest_OmitsSettingsWhenNoOverridesAreEnabled()
    {
        var settings = new DefaultChatSettings();
        var request = new CreateRunRequestDto
        {
            ConversationId = "conversation-id",
            Content = [new MessageContentInputDto { Type = "text", Text = "hello" }],
            Settings = settings.HasOverrides ? settings : null,
        };

        var json = JsonSerializer.Serialize(request, GaiaJson.Options);

        Assert.DoesNotContain("settings", json, StringComparison.Ordinal);
        Assert.DoesNotContain("topP", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AudioSessionService_DisposeIsIdempotentAndRejectsReuse()
    {
        var service = new AudioSessionService();

        service.Dispose();
        service.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.StartRecordingAsync());
    }

    private static ApiPrompt CreatePrompt(string name, List<PromptContentPiece> content) => new()
    {
        Id = "prompt-id",
        Name = name,
        Content = content,
        CreatedAt = DateTimeOffset.Parse("2026-08-19T12:00:00Z", global::System.Globalization.CultureInfo.InvariantCulture),
        UpdatedAt = DateTimeOffset.Parse("2026-08-19T12:00:00Z", global::System.Globalization.CultureInfo.InvariantCulture),
    };

    private static Conversation CreateConversation(string? assistantId) => new()
    {
        Id = "conversation-id",
        Title = "Conversation",
        Model = "openai/gpt-test",
        AssistantId = assistantId,
    };

    private sealed class BlockingMemoryService : IMemoryService
    {
        private readonly TaskCompletionSource<MemoryPage> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public MemoryPage? UnfilteredPage { get; init; }

        public CancellationToken RequestToken { get; private set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MemoryPage> ListAsync(string? query = null, int limit = 50, string? cursor = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(query) && UnfilteredPage is not null)
                return Task.FromResult(UnfilteredPage);

            RequestToken = cancellationToken;
            Started.TrySetResult();
            return _result.Task.WaitAsync(cancellationToken);
        }

        public void Complete(MemoryPage page) => _result.TrySetResult(page);

        public void Fail() => _result.TrySetException(new HttpRequestException("List unavailable"));

        public Task<MemoryItem> UpdateAsync(string memoryId, string content, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string memoryId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<FreshChatDefault> GetChatDefaultAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<FreshChatDefault> SetChatDefaultAsync(bool fresh, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<OrganizeMemoryReceipt> OrganizeAsync(string? projectId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<MemoryLearningPreference> GetLearningAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryLearningPreference> SetLearningAsync(bool enabled, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LearnedMemoryPage> ListLearnedAsync(string? cursor = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MemoryRevisionReceipt> ChangeLearnedAsync(string id, LearnedMemoryChange change, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task ForgetLearnedAsync(string id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ClearMemoriesResult> ClearAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class UnusedConversationService : IConversationService
    {
        public long UserEventCursor => 0;

        public Task EnsureHydratedCursorAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<Conversation>> GetConversationsAsync(ConversationsFilter? filter = null) => throw new NotSupportedException();
        public Task<ConversationRecallPreference> GetRecallPreferenceAsync() => throw new NotSupportedException();
        public Task<ConversationRecallPreference> UpdateRecallPreferenceAsync(bool enabled) => throw new NotSupportedException();
        public Task<List<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, bool includeIntermediate = false) => throw new NotSupportedException();
        public Task<Conversation?> CreateConversationAsync(CreateConversationParams parameters) => throw new NotSupportedException();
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
