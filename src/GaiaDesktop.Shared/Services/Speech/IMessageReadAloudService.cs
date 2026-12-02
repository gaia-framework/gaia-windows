using GaiaDesktop.Shared.ViewModels;

namespace GaiaDesktop.Shared.Services.Speech
{
    public interface IMessageReadAloudService : IDisposable
    {
        Task ReadAloudAsync(ChatMessageViewModel message);
        void Stop(ChatMessageViewModel? message = null);
    }
}
