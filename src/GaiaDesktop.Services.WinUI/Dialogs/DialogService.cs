using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Factories.Interfaces;
using Gaia.Sdk.Contracts.Models.Assistants;
using GaiaDesktop.Shared.Models.Dialogs;
using GaiaDesktop.Shared.Services.Common;

namespace GaiaDesktop.Services.WinUI.Dialogs
{
    /// <summary>
    /// Provides a service for opening specific dialogs within the application.
    /// </summary>
    public class DialogService : IDialogService
    {
        private readonly IDialogFactory _dialogFactory;

        public DialogService(IDialogFactory dialogFactory)
        {
            _dialogFactory = dialogFactory;
        }

        public async Task<bool> ShowDeleteDialogAsync(DeleteConfirmationRequest request)
        {
            return await _dialogFactory.ShowDeleteDialogAsync(request);
        }

        public async Task ShowCreateAssistantDialogAsync()
        {
            await _dialogFactory.ShowCreateAssistantDialogAsync();
        }

        public async Task ShowNewChatDialogAsync()
        {
            await _dialogFactory.ShowNewChatDialogAsync();
        }

        public async Task<Assistant?> ShowEditAssistantDialogAsync(Assistant assistant)
        {
            return await _dialogFactory.ShowEditAssistantDialogAsync(assistant);
        }

        public async Task<ChatSettingsResult?> ShowEditChatDialogAsync(ConversationDto conversation)
        {
            return await _dialogFactory.ShowEditChatDialogAsync(conversation);
        }

        public async Task ShowAssistantHelpDialogAsync()
        {
            await _dialogFactory.ShowAssistantHelpDialog();
        }

        public async Task ShowChatHelpDialogAsync()
        {
            await _dialogFactory.ShowChatHelpDialog();
        }

        public async Task ShowGenerateImageDialogAsync()
        {
            await _dialogFactory.ShowGenerateImageDialogAsync();
        }

    }
}
