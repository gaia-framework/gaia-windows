using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Models.Session;

namespace GaiaDesktop.Shared.Services.Session
{
    public interface IUserSessionService
    {
        event EventHandler<UserSessionConnectionStateChangedEvent>? ConnectionStateChanged;

        UserSessionConnectionState ConnectionState { get; }

        string? ActiveConversationId { get; }

        Task EnsureStartedAsync();

        Task StopAsync();

        Task ReconnectAsync();

        void SetActiveConversation(string? conversationId);

        void SetWindowActive(bool isActive);

        void SetWindowVisible(bool isVisible);

        void ReportInteraction();
    }
}