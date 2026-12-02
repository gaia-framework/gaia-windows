namespace Gaia.Sdk.Contracts.Dto.Conversations
{
    public class MarkConversationReadResponseDto
    {
        public string ConversationId { get; set; } = string.Empty;

        public long? LastReadMessageSequence { get; set; }
    }
}