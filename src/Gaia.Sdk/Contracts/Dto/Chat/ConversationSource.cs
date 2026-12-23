namespace Gaia.Sdk.Contracts.Dto.Chat;

public sealed record ConversationSource(string ConversationId, string MessageId, string Title, DateTimeOffset? Timestamp = null)
{
    public string ConversationId { get; } = ConversationId;
    public string MessageId { get; } = MessageId;
    public string Title { get; } = Title;
    public DateTimeOffset? Timestamp { get; } = Timestamp;
}
