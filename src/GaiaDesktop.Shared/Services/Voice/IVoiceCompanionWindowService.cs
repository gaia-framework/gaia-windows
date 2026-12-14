using System;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Voice
{
    public interface IVoiceCompanionWindowService
    {
        bool IsOpen { get; }
        bool IsVisible { get; }
        event Action? VisibilityChanged;

        Task ShowAsync();
        Task CloseAsync();
    }
}
