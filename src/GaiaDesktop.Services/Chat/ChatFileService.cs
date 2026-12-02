using Gaia.Sdk.Contracts.Dto.Chat;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Services.Chat;
using GaiaDesktop.Shared.Services.Files;
using System.Text;

namespace GaiaDesktop.Services.Chat
{
    public sealed class ChatFileService : IChatFileService
    {
        private readonly IFileService _fileService;

        public ChatFileService(IFileService fileService)
        {
            _fileService = fileService;
        }

        public async Task SaveMessagesToFileAsync(string filename, IEnumerable<ChatMessageDto> messages)
        {
            var content = new StringBuilder();
            foreach (var message in messages)
            {
                content.AppendLine(message.Role);
                content.AppendLine(message.Role == "assistant" ? "---------" : "----");
                content.AppendLine(ChatContentText.CombineText(message.Content));
                content.AppendLine();
            }

            await _fileService.SaveToFileAsync(filename, content.ToString());
        }
    }
}
