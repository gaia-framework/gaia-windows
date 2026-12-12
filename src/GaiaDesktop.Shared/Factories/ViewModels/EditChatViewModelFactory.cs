using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Services.Models;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Shared.ViewModels.Dialogs;
using GaiaDesktop.Shared.Models.Chat;
using System;
using System.Collections.Generic;
using System.Text;

namespace GaiaDesktop.Shared.Factories.ViewModels
{
    public interface IEditChatDialogViewModelFactory
    {
        Task<EditChatDialogViewModel> Create(ConversationDto conversation);
        Task<EditChatDialogViewModel> Create(string conversationId);
    }

    public class EditChatDialogViewModelFactory : IEditChatDialogViewModelFactory
    {
        private readonly IModelManagerService _modelManagerService;
        private readonly IConversationService _conversationService;
        private readonly IAssistantService _assistantService;
        private readonly ChatComposerDraftSession _drafts;

        public EditChatDialogViewModelFactory(
            IModelManagerService modelManagerService,
            IConversationService converationServices,
            IAssistantService assistantService,
            ChatComposerDraftSession drafts)
        {
            _modelManagerService = modelManagerService;
            _conversationService = converationServices;
            _assistantService = assistantService;
            _drafts = drafts;
        }

        public async Task<EditChatDialogViewModel> Create(ConversationDto conversation)
        {
            return new EditChatDialogViewModel(_modelManagerService, _conversationService, _assistantService, _drafts)
            {
                CurrentChat = conversation
            };
        }

        public async Task<EditChatDialogViewModel> Create(string conversationId)
        {
            var viewModel = new EditChatDialogViewModel(_modelManagerService, _conversationService, _assistantService, _drafts);
            await viewModel.LoadConversationAsync(conversationId);
            return viewModel;
        }
    }
}
