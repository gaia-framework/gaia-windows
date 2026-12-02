using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Events
{
    public class MessageReceivedEvent
    {
        public string ChatId { get; set; } = string.Empty;
        public ChatResponseDto Message { get; set; } = new();
    }
}
