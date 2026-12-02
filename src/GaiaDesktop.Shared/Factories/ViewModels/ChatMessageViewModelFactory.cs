using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Factories.Interfaces;
using GaiaDesktop.Shared.ViewModels;
using System;
using System.Collections.Generic;
using System.Text;

namespace GaiaDesktop.Shared.Factories.ViewModels
{
    public class ChatMessageViewModelFactory : IChatMessageViewModelFactory
    {
        public ChatMessageViewModel CreateViewModelFromDto(ChatMessageDto dto)
        {
            return CreateChatMessageViewModel(dto);
        }

        public T CreateViewModel<T>(ChatMessageDto dto) where T : ChatMessageViewModel
        {
            return CreateChatMessageViewModel(dto) as T
                ?? throw new InvalidOperationException($"The message view model cannot be converted to {typeof(T).Name}.");
        }

        private static ChatMessageViewModel CreateChatMessageViewModel(ChatMessageDto dto)
        {
            var viewModel = new ChatMessageViewModel(dto);
            if (dto is ChatErrorMessageDto error)
            {
                viewModel.ErrorMessage = error.ErrorMessage;
                viewModel.ErrorCode = error.ErrorCode;
                viewModel.ErrorRetryable = error.ErrorRetryable;
                viewModel.ErrorRunId = error.RunId;
                viewModel.IsTransientRunMessage = true;
            }

            return viewModel;
        }
    }
}
