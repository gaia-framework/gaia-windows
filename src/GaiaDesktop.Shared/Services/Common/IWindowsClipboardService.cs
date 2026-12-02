using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace GaiaDesktop.Shared.Services.Common
{
    public interface IWindowsClipboardService
    {
        void CopyToClipboard(ChatMessageDto message);
        void CopyToClipboard(string text);
        Task<byte[]?> GetImageFromClipboardAsync();
        Task<byte[]?> GetImageFromClipboardAsPngAsync();
    }
}
