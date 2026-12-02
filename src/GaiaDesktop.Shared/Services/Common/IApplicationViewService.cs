using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Common
{
    public interface IApplicationViewService
    {
        Task<bool> TryEnterPictureInPictureModeAsync();
    }
}