using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Events;
using GaiaDesktop.Shared.Services.Events;

namespace GaiaDesktop.Services.WinUI.Notification
{
    /// <summary>
    /// Class for displaying a message on the UI using InAppNotification from Microsoft Toolkit
    /// </summary>
    public class InAppNotificationService : IInAppNotificationService
    {
        private readonly IEventAggregator _eventAggregator;

        public InAppNotificationService(IEventAggregator eventAggregator)
        {
            _eventAggregator = eventAggregator;
        }

        /// <summary>
        /// Display a message on-screen to notify the user of something
        /// </summary>
        /// <param name="message">Message to display</param>
        /// <param name="duration">Duration in milliseconds</param>
        public void Display(string message, int duration = 5000)
        {
            _eventAggregator.PublishNotificationRaised(new NotificationRaisedEvent(message, duration));
        }
    }
}