using System.Collections.Generic;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Services.Chat
{
    public interface IChatFileService
    {
        Task SaveMessagesToFileAsync(string filename, IEnumerable<ChatMessageDto> messages);
    }
}
