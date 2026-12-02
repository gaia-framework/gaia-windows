using Gaia.Sdk.Contracts.Dto.Conversations;

namespace GaiaDesktop.Shared.Events
{
    public class ChatUpdatedEvent
    {
        public ConversationDto Conversation { get; set; } = new();
    }
}
