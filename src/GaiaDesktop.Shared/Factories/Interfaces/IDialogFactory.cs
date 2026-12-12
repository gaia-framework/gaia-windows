using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Models.Dialogs;

namespace GaiaDesktop.Shared.Factories.Interfaces
{
    /// <summary>
    /// Factory interface for creating dialogs.
    /// </summary>
    public interface IDialogFactory
    {
        Task ShowDialogAsync<T>(T dialog) where T : class;
        Task<bool> ShowDeleteDialogAsync(DeleteConfirmationRequest request);
        Task ShowCreateAssistantDialogAsync();
        Task ShowNewChatDialogAsync();
        Task<Assistant?> ShowEditAssistantDialogAsync(Assistant assistant);
        Task<ChatSettingsResult?> ShowEditChatDialogAsync(ConversationDto conversation);
        Task ShowAssistantHelpDialog();
        Task ShowChatHelpDialog();
        Task ShowGenerateImageDialogAsync();
    }
}
