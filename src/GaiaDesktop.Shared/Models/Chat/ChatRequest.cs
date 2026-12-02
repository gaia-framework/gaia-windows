using System.Collections.Generic;

namespace GaiaDesktop.Shared.Models.Chat
{
    public class ChatRequest<TSettings, TMessage>
    {
        public string ChatId { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string Instructions { get; set; } = string.Empty;
        public List<TMessage> Messages { get; set; } = [];
        public required TSettings Settings { get; set; }
    }
}
