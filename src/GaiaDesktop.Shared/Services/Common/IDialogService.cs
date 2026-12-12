using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Models.Dialogs;

namespace GaiaDesktop.Shared.Services.Common
{
    /// <summary>
    /// Interface that provides methods for displaying dialogs.
    /// </summary>
    public interface IDialogService
    {
        Task<bool> ShowDeleteDialogAsync(DeleteConfirmationRequest request);
        Task ShowCreateAssistantDialogAsync();
        Task ShowNewChatDialogAsync();
        Task<Assistant?> ShowEditAssistantDialogAsync(Assistant assistant);
        Task<ChatSettingsResult?> ShowEditChatDialogAsync(ConversationDto conversation);
        Task ShowAssistantHelpDialogAsync();
        Task ShowChatHelpDialogAsync();
        Task ShowGenerateImageDialogAsync();
    }
}
