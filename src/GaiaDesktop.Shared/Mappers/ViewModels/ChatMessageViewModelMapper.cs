using System;
using System.Collections.ObjectModel;
using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Mappers.Interfaces;
using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Shared.Mappers.ViewModels
{
    public class ChatMessageViewModelMapper : IChatMessageViewModelMapper
    {
        public ChatMessageDto MapToDto(ChatMessageViewModel viewModel)
        {
            return MapToChatMessageDto(viewModel);
        }

        private static ChatMessageDto MapToChatMessageDto(ChatMessageViewModel viewModel)
        {
            return new ChatMessageDto
            {
                Id = viewModel.Id,
                Sequence = viewModel.PersistedSequence,
                ConversationSources = viewModel.ConversationSources?.ToArray(),
                RunId = viewModel.SourceRunId,
                ConversationId = viewModel.ConversationId,
                Role = viewModel.Role,
                Content = viewModel.Content.ToList(),
                WebSources = viewModel.WebSources?.Clone(),
                Voice = viewModel.Voice,
                Realtime = string.IsNullOrWhiteSpace(viewModel.RealtimeSessionId) ? null : new ChatMessageRealtimeDto
                {
                    Source = new ChatMessageRealtimeSourceDto
                    {
                        SessionId = viewModel.RealtimeSessionId,
                        TurnId = viewModel.RealtimeTurnId,
                        EntryId = viewModel.RealtimeEntryId,
                        TimelineItemId = viewModel.RealtimeTimelineItemId,
                        ContentItemId = viewModel.RealtimeContentItemId,
                    },
                },
            };
        }

        public ChatMessageViewModel MapToViewModel(ChatMessageDto dto)
        {
            throw new NotImplementedException();
        }

        public void UpdateViewModelFromDto(ChatMessageDto dto, ChatMessageViewModel viewModel)
        {
            viewModel.UpdateFromDto(dto);
        }

        public void UpdateViewModelFromDto(ChatResponseDto dto, ChatMessageViewModel viewModel)
        {
            viewModel.ApplyPersistedMetadata(dto);
            viewModel.Role = dto.Role;
            viewModel.SourceRunId = dto.RunId ?? viewModel.SourceRunId;
            viewModel.Content = new ObservableCollection<MessageContentItem>(dto.Content);
        }
    }
}
