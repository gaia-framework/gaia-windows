using System.Collections.Generic;

namespace Gaia.Sdk.Contracts.Dto.Chat
{
    public class ChatRequestDto<TSettingsDto, TMessageDto>
    {
        public string Model { get; set; } = string.Empty;

        public string Instructions { get; set; } = string.Empty;

        public List<TMessageDto> Messages { get; set; } = [];

        public required TSettingsDto Settings { get; set; }
    }
}
