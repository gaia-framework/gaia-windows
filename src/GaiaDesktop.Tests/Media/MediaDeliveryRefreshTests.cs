using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Dto.Media;
using GaiaDesktop.Shared.Events;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Models.Dialogs;
using GaiaDesktop.Shared.Models.Files;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Events;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class MediaDeliveryRefreshTests
{
    [Fact]
    public async Task FailedImageRefresh_IsAttemptedOnlyOnceUntilDeliverySucceeds()
    {
        var mediaService = new RecordingMediaService();
        using var viewModel = new LibraryPageViewModel(
            mediaService,
            new NullNotificationService(),
            new NullDialogService(),
            new TestEventAggregator(),
            new NullFileDownloadService(),
            new NullLogger());

        await viewModel.LoadAsync();
        await viewModel.RefreshItemAsync("media-1");
        await viewModel.RefreshItemAsync("media-1");

        Assert.Equal(1, mediaService.GetCount);

        viewModel.MarkItemDeliverySucceeded("media-1");
        await viewModel.RefreshItemAsync("media-1");

        Assert.Equal(2, mediaService.GetCount);
    }

    private sealed class RecordingMediaService : IMediaService
    {
        public int GetCount { get; private set; }

        public Task<MediaListResponseDto> ListAsync(MediaListQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MediaListResponseDto
            {
                Items = [CreateMedia()],
            });

        public Task<MediaDto> GetAsync(string id, CancellationToken cancellationToken = default)
        {
            GetCount++;
            return Task.FromResult(CreateMedia());
        }

        public Task<MediaDto> RemoveFromLibraryAsync(string id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        private static MediaDto CreateMedia() => new()
        {
            Id = "media-1",
            Type = "image",
            MimeType = "image/jpeg",
            FileName = "image.jpg",
            SignedUrl = "https://example.test/image.jpg",
        };
    }

    private sealed class NullNotificationService : IInAppNotificationService
    {
        public void Display(string message, int duration = 3000) { }
    }

    private sealed class NullDialogService : IDialogService
    {
        public Task<bool> ShowDeleteDialogAsync(DeleteConfirmationRequest request) => Task.FromResult(false);
        public Task ShowCreateAssistantDialogAsync() => Task.CompletedTask;
        public Task ShowNewChatDialogAsync() => Task.CompletedTask;
        public Task<Assistant?> ShowEditAssistantDialogAsync(Assistant assistant) => Task.FromResult<Assistant?>(null);
        public Task<ChatSettingsResult?> ShowEditChatDialogAsync(ConversationDto conversation) => Task.FromResult<ChatSettingsResult?>(null);
        public Task ShowAssistantHelpDialogAsync() => Task.CompletedTask;
        public Task ShowChatHelpDialogAsync() => Task.CompletedTask;
        public Task ShowGenerateImageDialogAsync() => Task.CompletedTask;
    }

    private sealed class NullFileDownloadService : IFileDownloadService
    {
        public Task DownloadFilesToFolderAsync(IReadOnlyList<FileDownloadRequest> files) => Task.CompletedTask;
    }

    private sealed class TestEventAggregator : IEventAggregator
    {
        public event EventHandler<MessageReceivedEvent>? ChatMessageReceived;
        public event EventHandler<AssistantCreatedEvent>? AssistantCreated;
        public event EventHandler<NotificationRaisedEvent>? NotificationRaised;
        public event EventHandler<ChatUpdatedEvent>? ChatUpdated;
        public event EventHandler<ConversationDeletedEvent>? ConversationDeleted;
        public event EventHandler<ImageGeneratedEvent>? ImageGenerated;
        public event EventHandler<LogoutRequestedEvent>? LogoutRequested;
        public event EventHandler<OAuthCallbackReceivedEvent>? OAuthCallbackReceived;

        public void PublishMessageReceived(MessageReceivedEvent message) => ChatMessageReceived?.Invoke(this, message);
        public void PublishNewAssistantCreated(AssistantCreatedEvent assistantCreatedEvent) => AssistantCreated?.Invoke(this, assistantCreatedEvent);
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
