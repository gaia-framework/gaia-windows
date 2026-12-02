using GaiaDesktop.Shared.Models.Session;

namespace GaiaDesktop.Shared.Events
{
    public class UserSessionConnectionStateChangedEvent
    {
        public UserSessionConnectionStateChangedEvent(UserSessionConnectionState state)
        {
            State = state;
        }

        public UserSessionConnectionState State { get; }
    }
}