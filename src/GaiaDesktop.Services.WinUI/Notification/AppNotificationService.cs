using GaiaDesktop.Shared.Services.Common;
using Microsoft.Windows.AppNotifications.Builder;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppLifecycle;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Shared.Services.Auth;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.Enums;
using Gaia.Sdk.Contracts.Dto.Conversations;

namespace GaiaDesktop.Services.WinUI.Notification
{
    public class AppNotificationService : IAppNotificationService
    {
        private readonly IWindowHandleService _windowHandleService;
        private readonly IWindowManagerService _windowManagerService;
        private readonly INavigationService _navigationService;
        private readonly IConversationService _conversationService;
        private readonly IDispatcherService _dispatcherService;
        private readonly ITokenStorageService _tokens;
        private readonly IAuthService _auth;

        private bool _isInitialized;

        public AppNotificationService(
            IWindowHandleService windowHandleService,
            IWindowManagerService windowManagerService,
            INavigationService navigationService,
            IConversationService conversationService,
            IDispatcherService dispatcherService,
            ITokenStorageService tokens, IAuthService auth)
        {
            _windowHandleService = windowHandleService;
            _windowManagerService = windowManagerService;
            _navigationService = navigationService;
            _conversationService = conversationService;
            _dispatcherService = dispatcherService;
            _tokens = tokens;
            _auth = auth;
            _isInitialized = false;

            AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
        }

        private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
        {
            _ = HandleNotificationInvokedAsync(args);
        }

        private async Task HandleNotificationInvokedAsync(AppNotificationActivatedEventArgs args)
        {
            if (_tokens.IsTokenExpired())
            {
                var refreshed = false;
                try { refreshed = !string.IsNullOrEmpty(await _auth.RefreshTokenAsync()); }
                catch (Exception) { /* A failed refresh requires sign-in. */ }
                if (!refreshed)
                {
                    await _dispatcherService.RunOnUIThreadAsync(() =>
                    {
                        _windowManagerService.BringToForeground();
                        _navigationService.NavigateTo(NavigationPageKeys.LoginPage);
                    });
                    return;
                }
            }
            var target = AppNotificationTarget.Parse(args.Argument);
            object? parameter = null;
            var page = NavigationPageKeys.NotificationsPage;

            if (target.Kind == "workflow_run" && Guid.TryParse(target.TargetId, out _))
            {
                page = NavigationPageKeys.WorkflowsPage;
                parameter = target.TargetId;
            }
            if (target.Kind == "watcher" && !string.IsNullOrWhiteSpace(target.TargetId))
            {
                page = NavigationPageKeys.WatchersPage;
                parameter = target.TargetId;
            }

            if (target.Kind == "library")
            {
                page = NavigationPageKeys.LibraryPage;
                parameter = target.TargetId;
            }
            else if (string.Equals(target.Kind, "conversation", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(target.TargetId))
            {
                try
                {
                    var conversation = await _conversationService.GetConversationByIdAsync(target.TargetId);
                    if (conversation != null)
                    {
                        parameter = ConversationDto.FromConversation(conversation);
                        page = NavigationPageKeys.ChatPage;
                    }
                }
                catch
                {
                    parameter = null;
                }
            }

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                _windowManagerService.BringToForeground();
                if (parameter == null)
                {
                    _navigationService.NavigateTo(page);
                }
                else
                {
                    _navigationService.NavigateTo(page, parameter);
                }
            });
        }

        /// <summary>
        /// Initializes the notification system. Call this once when the app starts,
        /// after the Window is created and before showing notifications.
        /// </summary>
        public void Initialize()
        {
            if (_isInitialized)
                return;

            try
            {
                // Registers the application for notifications so it can show and receive them
                AppNotificationManager.Default.Register();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Windows app notification registration failed.", ex);
            }

            _isInitialized = true;
            var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activation.Kind == ExtendedActivationKind.AppNotification && activation.Data is AppNotificationActivatedEventArgs notification)
            {
                _ = HandleNotificationInvokedAsync(notification);
            }
        }

        /// <summary>
        /// Shows a simple notification with a title and message.
        /// </summary>
        public void ShowNotification(string title, string message, AppNotificationTarget? target = null)
        {
            if (!_isInitialized)
            {
                // Either throw or silently ignore.
                throw new InvalidOperationException("AppNotificationService not initialized. Call Initialize() first.");
            }

            // For now, only display notifications if the application is in a minimized state
            // If we change in the future, verify it doesn't conflict with the custom PiP mode
            var windowId = Win32Interop.GetWindowIdFromWindow(_windowHandleService.GetWindowHandle());
            var aw = AppWindow.GetFromWindowId(windowId);
            
            if (aw.Presenter is OverlappedPresenter presenter)
            {
                if (presenter.State == OverlappedPresenterState.Minimized)
                {
                    var builder = new AppNotificationBuilder()
                                    .AddText(title)
                                    .AddText(message);
                    target ??= AppNotificationTarget.NotificationsFeed;
                    builder.AddArgument("kind", target.Kind);
                    if (!string.IsNullOrWhiteSpace(target.TargetId))
                    {
                        builder.AddArgument("targetId", target.TargetId);
                    }

                    var notification = builder.BuildNotification();
                    AppNotificationManager.Default.Show(notification);
                }
            }
        }

        public void Unregister()
        {
            if (_isInitialized)
            {
                AppNotificationManager.Default.Unregister();
                _isInitialized = false;
            }
        }
    }
}
