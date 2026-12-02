using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Models.Chat;
using GaiaDesktop.Shared.Models.Chat;

namespace GaiaDesktop.Shared.Builders
{
    public class DefaultChatRequestBuilder : IChatRequestBuilder
    {
        public object BuildChatRequest(string model, string instructions, IEnumerable<object> messages, object settings, string chatId)
        {
            var defaultChatMessages = messages.Cast<ChatMessageDto>();
            var runSettings = (DefaultChatSettings)settings;

            var defaultChatRequest = new DefaultChatRequest
            {
                Model = model,
                Instructions = instructions,
                Messages = defaultChatMessages.ToList(),
                Settings = runSettings,
                ChatId = chatId
            };

            return defaultChatRequest;
        }
    }
}
