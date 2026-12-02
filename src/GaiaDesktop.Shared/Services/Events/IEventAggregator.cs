using System;
using GaiaDesktop.Shared.Events;

namespace GaiaDesktop.Shared.Services.Events
{
    public interface IEventAggregator
    { 
        event EventHandler<MessageReceivedEvent>? ChatMessageReceived;
        event EventHandler<AssistantCreatedEvent>? AssistantCreated;
        event EventHandler<NotificationRaisedEvent>? NotificationRaised;
        event EventHandler<ChatUpdatedEvent>? ChatUpdated;
        event EventHandler<ConversationDeletedEvent>? ConversationDeleted;
        event EventHandler<ImageGeneratedEvent>? ImageGenerated;
        event EventHandler<LogoutRequestedEvent>? LogoutRequested;
        event EventHandler<OAuthCallbackReceivedEvent>? OAuthCallbackReceived;

        void PublishMessageReceived(MessageReceivedEvent message);
        void PublishNewAssistantCreated(AssistantCreatedEvent assistantCreatedEvent);
        void PublishNotificationRaised(NotificationRaisedEvent notificationRaisedEvent);
        void PublishChatUpdated(ChatUpdatedEvent chatUpdatedEvent);
        void PublishConversationDeleted(ConversationDeletedEvent conversationDeletedEvent);
        void PublishImageGenerated(ImageGeneratedEvent imageGeneratedEvent);
        void PublishLogoutRequested(LogoutRequestedEvent logoutRequestedEvent);
        void PublishOAuthCallbackReceived(OAuthCallbackReceivedEvent oauthCallbackReceivedEvent);
    }
}
