using GaiaDesktop.Shared.Services.Common;
using Microsoft.Windows.AppNotifications.Builder;
using Microsoft.Windows.AppNotifications;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Shared.Services.Auth;
using System;
using System.Runtime.InteropServices;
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
        private readonly IGaiaAuthorizationNotifications? _authorization;
        private readonly InsightsClient _insights;

        private bool _isInitialized;

        public AppNotificationService(
            IWindowHandleService windowHandleService,
            IWindowManagerService windowManagerService,
            INavigationService navigationService,
            IConversationService conversationService,
            IDispatcherService dispatcherService,
            ITokenStorageService tokens, IAuthService auth,
            INotificationsClient notifications, IGaiaEndpointProvider endpoint,
            IGaiaTokenProvider tokenProvider, InsightsClient insights)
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
            _authorization = tokenProvider as IGaiaAuthorizationNotifications;
            _insights = insights;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        public bool IsWindowActive => GetForegroundWindow() == _windowHandleService.GetWindowHandle();

        private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
        {
            _ = ActivateAsync(args.Argument);
        }

        public async Task ActivateAsync(string arguments)
        {
            var server = _endpoint.ApiBaseUrl;
            if (!await EnsureAuthenticatedAsync())
                return;
            var target = AppNotificationTarget.Parse(arguments);
            var token = _tokens.GetToken();
            var generation = _authorization?.AuthorizationGeneration;
            var (page, parameter) = await ResolveDestinationAsync(target);

            await _dispatcherService.RunOnUIThreadAsync(() =>
            {
                _windowManagerService.BringToForeground();
                if (target.Kind is "insights" or "insight" or "activity" &&
                    (server != _endpoint.ApiBaseUrl || token != _tokens.GetToken() || _tokens.IsTokenExpired() ||
                     generation != _authorization?.AuthorizationGeneration))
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

        private async Task<ConversationDto?> LoadNotificationConversationAsync(string conversationId)
        {
            try
            {
                var conversation = await _conversationService.GetConversationByIdAsync(conversationId);
                return conversation == null ? null : ConversationDto.FromConversation(conversation);
            }
            catch
            {
                // A deleted or inaccessible chat falls back to the notifications page.
                return null;
            }
        }

        private async Task<(NavigationPageKeys Page, object? Parameter)> ResolveDestinationAsync(AppNotificationTarget target)
        {
            object? parameter = null;
            var page = NavigationPageKeys.NotificationsPage;

            if (target.Kind is "insights" or "insight" && await VerifyInsightTargetAsync(target))
            {
                page = NavigationPageKeys.InsightsPage;
                parameter = target.TargetId;
            }

            if (target.Kind == "activity" && await VerifyActivityAsync(target))
            {
                page = NavigationPageKeys.ActivityPage;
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
                parameter = await LoadNotificationConversationAsync(target.TargetId);
                if (parameter != null)
                    page = NavigationPageKeys.ChatPage;
            }

            return (page, parameter);
        }

        private async Task<bool> EnsureAuthenticatedAsync()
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
                    return false;
                }
            }

            return true;
        }

        private async Task<bool> VerifyActivityAsync(AppNotificationTarget target)
        {
            try
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var preferences = await _notifications.GetPreferencesAsync(deadline.Token);
                var feed = await _notifications.ListNotificationsAsync(false, deadline.Token);
                return target.MatchesActivity(preferences.UserId, feed.Notifications);
            }
            catch (Exception)
            {
                return false;
            }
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
                if (!InsightPush.MatchesActivation(target, preferences.UserId, feed.Notifications))
                    return false;

                var status = await _insights.GetStatusAsync(deadline.Token);
                if (!status.Available || status.Shadow)
                    return false;

                var settings = await _insights.GetPreferencesAsync(deadline.Token);
                if (!settings.Enabled || settings.Paused || settings.Shadow == true)
                    return false;

                if (target.TargetId is not { } id)
                    return true;

                var item = await _insights.GetAsync(id, deadline.Token);
                if (item.Delivery?.NotificationId is { } currentId && currentId != target.NotificationId)
                    return false;

                return InsightPush.CanOpen(item, id, status.ServerTime, settings);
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
                AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
                AppNotificationManager.Default.Register();
            }
            catch (Exception ex)
            {
                AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
                throw new InvalidOperationException("Windows app notification registration failed.", ex);
            }

            _isInitialized = true;
        }

        /// <summary>
        /// Shows a simple notification with a title and message.
        /// </summary>
        public void ShowNotification(string title, string message, AppNotificationTarget? target = null, bool allowWhenUnfocused = false)
        {
            if (!_isInitialized)
            {
                // Either throw or silently ignore.
                throw new InvalidOperationException("AppNotificationService not initialized. Call Initialize() first.");
            }

            // Insights and video delivery already checked foreground state and preferences.
            if (allowWhenUnfocused || target?.Kind is "insight" or "insights")
            {
                AppNotificationManager.Default.Show(BuildNotification(title, message, target));
                return;
            }

            var windowId = Win32Interop.GetWindowIdFromWindow(_windowHandleService.GetWindowHandle());
            var aw = AppWindow.GetFromWindowId(windowId);

            if (aw.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
            {
                AppNotificationManager.Default.Show(BuildNotification(title, message, target));
            }
        }

        public static AppNotification BuildNotification(string title, string message, AppNotificationTarget? target)
        {
            target ??= AppNotificationTarget.NotificationsFeed;
            var builder = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .AddArgument("kind", target.Kind);

            if (!string.IsNullOrWhiteSpace(target.TargetId))
                builder.AddArgument("targetId", target.TargetId);

            if (!string.IsNullOrWhiteSpace(target.NotificationId))
                builder.AddArgument("notificationId", target.NotificationId);

            return builder.BuildNotification();
        }

        public void Unregister()
        {
            if (_isInitialized)
            {
                AppNotificationManager.Default.Unregister();
                AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
                _isInitialized = false;
            }
        }
    }
}
