namespace GaiaDesktop.Shared.Events
{
    public class ConversationDeletedEvent
    {
        public ConversationDeletedEvent(string conversationId)
        {
            ConversationId = conversationId;
        }

        public string ConversationId { get; }
    }
}