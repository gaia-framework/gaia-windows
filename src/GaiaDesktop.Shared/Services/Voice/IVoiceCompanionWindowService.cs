using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Voice
{
    public interface IVoiceCompanionWindowService
    {
        bool IsOpen { get; }
        Task ShowAsync();
        Task CloseAsync();
    }
}