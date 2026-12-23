using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;

namespace GaiaDesktop.Shared.Services.Conversations
{
    public interface IConversationRecallNotifications
    {
        event EventHandler<bool>? RecallAvailabilityChanged;
    }

    public interface IConversationService
    {
        long UserEventCursor { get; }

        Task EnsureHydratedCursorAsync(CancellationToken cancellationToken = default);

        Task<List<Conversation>> GetConversationsAsync(ConversationsFilter? filter = null);
        Task<ConversationRecallPreference> GetRecallPreferenceAsync();
        Task<ConversationRecallPreference> UpdateRecallPreferenceAsync(bool enabled);
        Task<List<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, bool includeIntermediate = false);
        Task<Conversation> SetPinAsync(string conversationId, bool pinned, long pinRevision, string? clientMutationId = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        Task<MessagePage> GetMessagePageAsync(string conversationId, MessagePageRequest options,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        Task<Conversation?> CreateConversationAsync(CreateConversationParams parameters);
        Task<bool> UpdateConversationAsync(UpdateConversationParams parameters);
        Task<Conversation?> GetConversationByIdAsync(string conversationId);
        Task<long?> MarkConversationReadAsync(string conversationId, long? readThroughSequence = null);
        Task<bool> DeleteConversationAsync(string conversationId);
    }
}
