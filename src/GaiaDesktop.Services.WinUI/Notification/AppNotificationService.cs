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
using Gaia.Sdk.Core;
using Gaia.Sdk.Notifications;
using System.Threading;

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
        private readonly INotificationsClient _notifications;
        private readonly IGaiaEndpointProvider _endpoint;

        private bool _isInitialized;

        public AppNotificationService(
            IWindowHandleService windowHandleService,
            IWindowManagerService windowManagerService,
            INavigationService navigationService,
            IConversationService conversationService,
            IDispatcherService dispatcherService,
            ITokenStorageService tokens, IAuthService auth,
            INotificationsClient notifications, IGaiaEndpointProvider endpoint)
        {
            _windowHandleService = windowHandleService;
            _windowManagerService = windowManagerService;
            _navigationService = navigationService;
            _conversationService = conversationService;
            _dispatcherService = dispatcherService;
            _tokens = tokens;
            _auth = auth;
            _notifications = notifications;
            _endpoint = endpoint;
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
            var token = _tokens.GetToken();
            var server = _endpoint.ApiBaseUrl;
            object? parameter = null;
            var page = NavigationPageKeys.NotificationsPage;

            if (target.Kind is "insights" or "insight" && await VerifyInsightTargetAsync(target))
            {
                page = NavigationPageKeys.InsightsPage;
                parameter = target.TargetId;
            }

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
                if (target.Kind is "insights" or "insight" &&
                    (server != _endpoint.ApiBaseUrl || token != _tokens.GetToken() || _tokens.IsTokenExpired()))
                    return;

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

        private async Task<bool> VerifyInsightTargetAsync(AppNotificationTarget target)
        {
            if (!AppNotificationTarget.IsInsightId(target.NotificationId))
                return false;

            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var preferences = await _notifications.GetPreferencesAsync(deadline.Token);
                var feed = await _notifications.ListNotificationsAsync(false, deadline.Token);
                return InsightPush.MatchesActivation(target, preferences.UserId, feed.Notifications);
            }
            catch (Exception)
            {
                // An old alert may outlive the account or its permission. Never follow an unverified ID.
                return false;
            }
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

                    if (!string.IsNullOrWhiteSpace(target.NotificationId))
                        builder.AddArgument("notificationId", target.NotificationId);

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
