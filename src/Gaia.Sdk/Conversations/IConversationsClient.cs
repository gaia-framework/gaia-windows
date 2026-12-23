using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Models.Chat;
using Gaia.Sdk.Contracts.Models.Conversations;

namespace Gaia.Sdk.Conversations;

public interface IConversationsClient
{
    Task<ConversationListResponse> GetConversationsAsync(ConversationsFilter? filter = null, CancellationToken cancellationToken = default);
    Task<ConversationRecallPreference> GetRecallPreferenceAsync(CancellationToken cancellationToken = default);
    Task<ConversationRecallPreference> UpdateRecallPreferenceAsync(bool enabled, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ChatMessage>> GetMessagesByConversationIdAsync(string conversationId, bool includeIntermediate, CancellationToken cancellationToken = default);

    Task<Conversation> SetPinAsync(string conversationId, bool pinned, long pinRevision, string? clientMutationId = null,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task<MessagePage> GetMessagePageAsync(string conversationId, MessagePageRequest options,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    Task<Conversation?> CreateConversationAsync(CreateConversationParams parameters, CancellationToken cancellationToken = default);

    Task<bool> UpdateConversationAsync(UpdateConversationParams parameters, CancellationToken cancellationToken = default);

    Task<Conversation?> GetConversationByIdAsync(string conversationId, CancellationToken cancellationToken = default);

    Task<long?> MarkConversationReadAsync(string conversationId, long? readThroughSequence = null, CancellationToken cancellationToken = default);

    Task UpdateConversationModelAsync(string conversationId, string model, CancellationToken cancellationToken = default);

    Task ClearConversationContextAsync(string conversationId, CancellationToken cancellationToken = default);

    Task<bool> DeleteConversationAsync(string conversationId, CancellationToken cancellationToken = default);
}
