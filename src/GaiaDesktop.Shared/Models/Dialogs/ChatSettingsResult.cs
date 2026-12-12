using Gaia.Sdk.Contracts.Dto.Conversations;

namespace GaiaDesktop.Shared.Models.Dialogs;

/// <summary>Apply local per-model choices only after the conversation change succeeds.</summary>
public sealed record ChatSettingsResult(ConversationDto Conversation, Action? ApplyModelOptions = null);
