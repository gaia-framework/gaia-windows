using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Shared.Mappers.Interfaces
{
    public interface IChatMessageViewModelMapper
    {
        ChatMessageDto MapToDto(ChatMessageViewModel viewModel);
        ChatMessageViewModel MapToViewModel(ChatMessageDto dto);
        void UpdateViewModelFromDto(ChatMessageDto dto, ChatMessageViewModel viewModel);
        void UpdateViewModelFromDto(ChatResponseDto dto, ChatMessageViewModel viewModel);
    }
}