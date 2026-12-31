using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using GaiaDesktop.Shared.Models.Notifications;

namespace GaiaDesktop.Shared.Services.Common
{
    public interface IAppNotificationService
    {
        /// <summary>
        /// Initializes the notification system. Call this once at application startup.
        /// </summary>
        void Initialize();

        bool IsWindowActive { get; }

        Task ActivateAsync(string arguments);

        /// <summary>
        /// Shows a basic notification with the provided title and message.
        /// </summary>
        /// <param name="title">Notification title text.</param>
        /// <param name="message">Notification body text.</param>
        /// <param name="target">Where to navigate when the notification is activated.</param>
        /// <param name="allowWhenUnfocused">The caller has verified the window is inactive even if it is still visible.</param>
        void ShowNotification(string title, string message, AppNotificationTarget? target = null, bool allowWhenUnfocused = false);
    }
}
