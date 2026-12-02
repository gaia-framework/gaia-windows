using System;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Events;

namespace GaiaDesktop.Services.Events
{
    public class EventAggregator : IEventAggregator
    {
        public event EventHandler<MessageReceivedEvent>? ChatMessageReceived;
        public event EventHandler<AssistantCreatedEvent>? AssistantCreated;
        public event EventHandler<NotificationRaisedEvent>? NotificationRaised;
        public event EventHandler<ChatUpdatedEvent>? ChatUpdated;
        public event EventHandler<ConversationDeletedEvent>? ConversationDeleted;
        public event EventHandler<ImageGeneratedEvent>? ImageGenerated;
        public event EventHandler<LogoutRequestedEvent>? LogoutRequested;
        public event EventHandler<OAuthCallbackReceivedEvent>? OAuthCallbackReceived;


        public void PublishMessageReceived(MessageReceivedEvent message)
        {
            ChatMessageReceived?.Invoke(this, message);
        }

        public void PublishNewAssistantCreated(AssistantCreatedEvent assistantCreatedEvent)
        {
            AssistantCreated?.Invoke(this, assistantCreatedEvent);
        }

        public void PublishNotificationRaised(NotificationRaisedEvent notificationRaisedEvent)
        {
            NotificationRaised?.Invoke(this, notificationRaisedEvent);
        }


        public void PublishChatUpdated(ChatUpdatedEvent chatUpdatedEvent)
        {
            ChatUpdated?.Invoke(this, chatUpdatedEvent);
        }

        public void PublishConversationDeleted(ConversationDeletedEvent conversationDeletedEvent)
        {
            ConversationDeleted?.Invoke(this, conversationDeletedEvent);
        }

        public void PublishImageGenerated(ImageGeneratedEvent imageGeneratedEvent)
        { 
            ImageGenerated?.Invoke(this, imageGeneratedEvent);
        }

        public void PublishLogoutRequested(LogoutRequestedEvent logoutRequestedEvent)
        {
            LogoutRequested?.Invoke(this, logoutRequestedEvent);
        }

        public void PublishOAuthCallbackReceived(OAuthCallbackReceivedEvent oauthCallbackReceivedEvent)
        {
            OAuthCallbackReceived?.Invoke(this, oauthCallbackReceivedEvent);
        }
    }    
}
