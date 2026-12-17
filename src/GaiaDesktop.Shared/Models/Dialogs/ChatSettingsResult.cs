using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Models.Conversations;

namespace GaiaDesktop.Shared.Models.Dialogs;

/// <summary>Apply local per-model choices only after the conversation change succeeds.</summary>
public sealed record ChatSettingsResult(ConversationDto Conversation, Action? ApplyModelOptions = null)
{
    internal UpdateConversationParams ToUpdate() => new()
    {
        Id = Conversation.Id,
        Instructions = Conversation.Instructions,
        Title = Conversation.Title,
        Model = Conversation.Model,
        Fresh = Conversation.FreshChanged ? Conversation.Fresh : null,
        WorkUpdates = Conversation.WorkUpdatesChanged ? Conversation.WorkUpdates : null,
        Delegation = Conversation.Delegation
    };

    // A save confirms only the submitted settings. The dialog's summary and
    // untouched privacy settings can already be older than a realtime update.
    internal static ConversationDto SavedChanges(UpdateConversationParams update) => new()
    {
        Id = update.Id,
        Instructions = update.Instructions,
        Title = update.Title ?? string.Empty,
        Model = update.Model ?? string.Empty,
        Fresh = update.Fresh,
        FreshChanged = update.Fresh.HasValue,
        WorkUpdates = update.WorkUpdates,
        WorkUpdatesChanged = update.WorkUpdates != null,
        Delegation = update.Delegation
    };
}
