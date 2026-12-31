using Gaia.Sdk.Notifications;
using Gaia.Sdk.Contracts.Models.Notifications;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Authentication;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Notifications;

namespace GaiaDesktop.Services.Notifications
{
    public partial class NotificationService : INotificationService, IInsightUpdates, IActivityUpdates
    {
        public event Action? ActivityChanged;

        public void InvalidateActivity() => ActivityChanged?.Invoke();

        private readonly ITokenStorageService _tokenStorageService;
        private readonly IUserSettingsService _userSettingsService;
        private readonly IAppNotificationService _appNotificationService;
        private readonly IInAppNotificationService _inAppNotificationService;
        private readonly IWindowsPushChannelService _windowsPushChannelService;
        private readonly INotificationsClient _notificationsClient;
        private readonly ILoggerService _loggerService;
        private readonly object _syncRoot = new();
        private readonly IDispatcherService? _dispatcher;

        private List<NotificationItem> _notifications = new();
        private NotificationPreferences? _preferences;
        private NotificationPushConfig? _pushConfig;
        private DateTimeOffset? _windowsToastUntil;
        private int _unreadCount;
        private long _userEventCursor;
        private bool _isInitialized;

        public NotificationService(
            ITokenStorageService tokenStorageService,
            IUserSettingsService userSettingsService,
            IAppNotificationService appNotificationService,
            IInAppNotificationService inAppNotificationService,
            IWindowsPushChannelService windowsPushChannelService,
            INotificationsClient notificationsClient,
            ILoggerService loggerService,
            IDispatcherService? dispatcher = null,
            Gaia.Sdk.Insights.InsightsClient? insights = null,
            Gaia.Sdk.Core.IGaiaEndpointProvider? endpoint = null,
            Gaia.Sdk.Core.IGaiaTokenProvider? tokenProvider = null,
            Gaia.Sdk.Activity.ActivityClient? activity = null)
        {
            _tokenStorageService = tokenStorageService;
            _userSettingsService = userSettingsService;
            _appNotificationService = appNotificationService;
            _inAppNotificationService = inAppNotificationService;
            _windowsPushChannelService = windowsPushChannelService;
            _notificationsClient = notificationsClient;
            _loggerService = loggerService;
            _dispatcher = dispatcher;
            _insights = insights;
            _activity = activity;
            _endpoint = endpoint;
            _authorization = tokenProvider as Gaia.Sdk.Core.IGaiaAuthorizationNotifications;
            if (windowsPushChannelService is IInsightPushEvents pushEvents)
                pushEvents.InsightReceived += OnInsightReceived;

            if (windowsPushChannelService is IActivityPushEvents activityPush)
                activityPush.ActivityReceived += OnAssignmentReceivedAsync;
        }

        public event EventHandler? StateChanged;

        public IReadOnlyList<NotificationItem> Notifications
        {
            get
            {
                lock (_syncRoot)
                {
                    return _notifications.ToList();
                }
            }
        }

        public NotificationPreferences? Preferences
        {
            get
            {
                lock (_syncRoot)
                {
                    return _preferences;
                }
            }
        }

        public NotificationPushConfig? PushConfig
        {
            get
            {
                lock (_syncRoot)
                {
                    return _pushConfig;
                }
            }
        }

        public int UnreadCount
        {
            get
            {
                lock (_syncRoot)
                {
                    return _unreadCount;
                }
            }
        }

        public long UserEventCursor
        {
            get
            {
                lock (_syncRoot)
                {
                    return _userEventCursor;
                }
            }
        }

        public bool IsInitialized
        {
            get
            {
                lock (_syncRoot)
                {
                    return _isInitialized;
                }
            }
        }

        public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
        {
            if (IsInitialized)
            {
                return;
            }

            await RefreshAsync(false, cancellationToken);
        }

        public async Task RefreshAsync(bool includeArchived = false, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(_tokenStorageService.GetToken()))
            {
                Reset();
                return;
            }

            try
            {
                var scope = CurrentNotificationScope;
                var pushConfig = await _notificationsClient.GetPushConfigAsync(cancellationToken);
                var preferences = await _notificationsClient.GetPreferencesAsync(cancellationToken);
                var notifications = await _notificationsClient.ListNotificationsAsync(includeArchived, cancellationToken);

                lock (_syncRoot)
                {
                    if (scope != CurrentNotificationScope)
                        return;

                    if (_videoScope != scope || _preferences?.UserId != preferences.UserId)
                    {
                        _presentedVideoIds.Clear();
                        _windowsToastUntil = null;
                    }

                    _videoScope = scope;
                    _pushConfig = pushConfig;
                    _preferences = EnsurePreferenceDefaults(preferences);
                    _notifications = notifications.Notifications.OrderByDescending(item => item.CreatedAt).ToList();
                    _unreadCount = notifications.UnreadCount;
                    _userEventCursor = notifications.Continuation?.UserEvents?.Cursor ?? 0;
                    _isInitialized = true;
                }

                await RefreshWindowsPushAsync(pushConfig, cancellationToken);
                RaiseStateChanged();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to refresh notifications from GAIA API.");
                throw;
            }
        }

        public async Task MarkAsReadAsync(string notificationId, CancellationToken cancellationToken = default)
        {
            try
            {
                var notification = await _notificationsClient.MarkAsReadAsync(notificationId, cancellationToken);
                ApplyUpdated(notification);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to mark notification as read through GAIA API.");
                throw;
            }
        }

        public async Task MarkAllAsReadAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var response = await _notificationsClient.MarkAllAsReadAsync(cancellationToken);
                ApplyAllRead(response.UpdatedAt, response.UnreadCount);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to mark all notifications as read through GAIA API.");
                throw;
            }
        }

        public async Task MarkAsUnreadAsync(string notificationId, CancellationToken cancellationToken = default)
        {
            try
            {
                var notification = await _notificationsClient.MarkAsUnreadAsync(notificationId, cancellationToken);
                ApplyUpdated(notification);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to mark notification as unread through GAIA API.");
                throw;
            }
        }

        public async Task ArchiveAsync(string notificationId, CancellationToken cancellationToken = default)
        {
            try
            {
                var notification = await _notificationsClient.ArchiveAsync(notificationId, cancellationToken);
                ApplyUpdated(notification);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to archive notification through GAIA API.");
                throw;
            }
        }

        public async Task DeleteAsync(string notificationId, CancellationToken cancellationToken = default)
        {
            try
            {
                await _notificationsClient.DeleteAsync(notificationId, cancellationToken);
                ApplyDeleted(notificationId);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to delete notification through GAIA API.");
                throw;
            }
        }

        public async Task UpdatePreferencesAsync(UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default)
        {
            try
            {
                var scope = CurrentNotificationScope;
                var preferences = await _notificationsClient.UpdatePreferencesAsync(request, cancellationToken);

                lock (_syncRoot)
                {
                    if (scope != CurrentNotificationScope)
                        return;

                    _preferences = EnsurePreferenceDefaults(preferences);
                }

                RaiseStateChanged();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to update notification preferences through GAIA API.");
                throw;
            }
        }

        public void ApplyCreated(NotificationItem notification, bool replayed, bool isWindowActive, string? activeConversationId)
        {
            bool video = IsVideoResult(notification.Type);
            lock (_syncRoot)
            {
                if (video && !MatchesVideoOwner(notification))
                    return;

                // A feed refresh can beat a created event. Keep any newer read or archive state.
                UpsertNotificationLocked(notification, preserveExisting: video);
                _unreadCount = _notifications.Count(item => !item.Read && !item.Archived);
            }

            if (notification.Type == "insight.available")
            {
                InvalidateInsights(InsightChange.Items);
                if (!replayed)
                    _ = VerifyInsightAsync(notification.Id, fromPush: false);
            }
            else if (notification.Type == "activity.updated")
            {
                // Inbox events are unconditional. Only the separate push can authorize an interruption.
                InvalidateActivity();
            }
            else if (!replayed && video)
            {
                ShowLiveVideoResult(notification, isWindowActive);
            }
            else if (!replayed)
            {
                MaybeShowToast(notification, isWindowActive, activeConversationId);
            }

            RaiseStateChanged();
        }

        public void ApplyUpdated(NotificationItem notification)
        {
            lock (_syncRoot)
            {
                UpsertNotificationLocked(notification);
                _unreadCount = _notifications.Count(item => !item.Read && !item.Archived);
            }

            if (notification.Type == "insight.available")
                InvalidateInsights(InsightChange.Items);

            RaiseStateChanged();
        }

        public void ApplyAllRead(DateTimeOffset updatedAt, int unreadCount)
        {
            lock (_syncRoot)
            {
                foreach (var notification in _notifications.Where(item => !item.Archived && !item.Read))
                {
                    notification.Read = true;
                    notification.ReadAt = updatedAt;
                    notification.UpdatedAt = updatedAt;
                }

                _unreadCount = unreadCount;
            }

            RaiseStateChanged();
        }

        public void ApplyReadState(string notificationId, bool isRead, DateTimeOffset updatedAt)
        {
            lock (_syncRoot)
            {
                var notification = _notifications.FirstOrDefault(item => item.Id == notificationId);
                if (notification == null)
                {
                    return;
                }

                notification.Read = isRead;
                notification.ReadAt = isRead ? updatedAt : null;
                notification.UpdatedAt = updatedAt;
                _unreadCount = _notifications.Count(item => !item.Read && !item.Archived);
            }

            RaiseStateChanged();
        }

        public void ApplyArchivedState(string notificationId, bool isArchived, DateTimeOffset updatedAt)
        {
            lock (_syncRoot)
            {
                var notification = _notifications.FirstOrDefault(item => item.Id == notificationId);
                if (notification == null)
                {
                    return;
                }

                notification.Archived = isArchived;
                notification.ArchivedAt = isArchived ? updatedAt : null;
                notification.UpdatedAt = updatedAt;
                _unreadCount = _notifications.Count(item => !item.Read && !item.Archived);
            }

            RaiseStateChanged();
        }

        public void ApplyDeleted(string notificationId)
        {
            bool insight;
            lock (_syncRoot)
            {
                insight = _notifications.Any(item => item.Id == notificationId && item.Type == "insight.available");
                _notifications = _notifications
                    .Where(notification => notification.Id != notificationId)
                    .OrderByDescending(notification => notification.CreatedAt)
                    .ToList();
                _unreadCount = _notifications.Count(item => !item.Read && !item.Archived);
            }

            if (insight)
                InvalidateInsights(InsightChange.Items);

            RaiseStateChanged();
        }

        public void Reset()
        {
            lock (_syncRoot)
            {
                _notifications = new List<NotificationItem>();
                Interlocked.Increment(ref permissionVersion);
                presentedInsights.Clear();
                _presentedVideoIds.Clear();
                _videoScope = null;
                _preferences = null;
                _pushConfig = null;
                _windowsToastUntil = null;
                _unreadCount = 0;
                _userEventCursor = 0;
                _isInitialized = false;
            }

            RaiseStateChanged();
        }

        private async Task RefreshWindowsPushAsync(NotificationPushConfig pushConfig, CancellationToken cancellationToken)
        {
            // An inconclusive refresh does not revoke a previously confirmed channel.
            if (!pushConfig.Windows.Enabled
                || !pushConfig.SupportedProviders.Contains(NotificationPushProviders.WindowsPush)
                || !_windowsPushChannelService.IsSupported)
            {
                SetWindowsToastExpiry(pushConfig, null);
                return;
            }

            var channel = await _windowsPushChannelService.TryCreateChannelAsync(cancellationToken);
            if (channel == null || string.IsNullOrWhiteSpace(channel.Uri))
                return;

            var endpoints = await _notificationsClient.GetPushEndpointsAsync(cancellationToken);
            var deviceId = GetOrCreateDeviceId();
            var existingEndpoint = endpoints.FirstOrDefault(endpoint =>
                string.Equals(endpoint.Provider, NotificationPushProviders.WindowsPush, StringComparison.Ordinal)
                && string.Equals(endpoint.DeviceId, deviceId, StringComparison.Ordinal));

            // A missing, changed, or disabled endpoint gives local delivery ownership back
            // immediately, including when its replacement fails to register.
            var sameChannel = existingEndpoint?.Address == channel.Uri;
            SetWindowsToastExpiry(pushConfig, sameChannel ? WindowsToastExpiry(existingEndpoint, channel, pushConfig.Windows) : null);
            if (sameChannel && existingEndpoint?.Metadata is { } metadata &&
                metadata.GetValueOrDefault("platform")?.ToString() == "winui" &&
                metadata.GetValueOrDefault("insightNotificationType")?.ToString() == "raw" &&
                metadata.GetValueOrDefault("activityNotificationType")?.ToString() == "raw")
            {
                return;
            }

            // Upgrade a registered channel in place. Removing it first would leave a
            // delivery gap if the request to advertise raw Insights and Activity failed.
            if (existingEndpoint != null && !sameChannel)
            {
                await _notificationsClient.UnregisterPushEndpointAsync(NotificationPushProviders.WindowsPush, deviceId, cancellationToken);
            }

            var registered = await _notificationsClient.RegisterPushEndpointAsync(new RegisterNotificationPushEndpointRequest
            {
                Provider = NotificationPushProviders.WindowsPush,
                DeviceType = NotificationPushDeviceTypes.Desktop,
                DeviceId = deviceId,
                Address = channel.Uri,
                Subscription = new Dictionary<string, object?>
                {
                    ["expirationTime"] = channel.ExpiresAt?.ToString("O"),
                },
                Metadata = new Dictionary<string, object?>
                {
                    ["notificationType"] = pushConfig.Windows.DefaultNotificationType,
                    ["platform"] = "winui",
                    ["insightNotificationType"] = "raw",
                    ["activityNotificationType"] = "raw",
                },
                UserAgent = Environment.OSVersion.VersionString,
            }, cancellationToken);

            SetWindowsToastExpiry(pushConfig, WindowsToastExpiry(registered, channel, pushConfig.Windows));
        }

        private void SetWindowsToastExpiry(NotificationPushConfig pushConfig, DateTimeOffset? expiry)
        {
            lock (_syncRoot)
            {
                if (ReferenceEquals(_pushConfig, pushConfig))
                    _windowsToastUntil = expiry;
            }
        }

        private static DateTimeOffset? WindowsToastExpiry(NotificationPushEndpoint? endpoint, WindowsPushChannelInfo channel,
            NotificationWindowsPushConfig config)
        {
            if (endpoint is not { Status: "active", Provider: NotificationPushProviders.WindowsPush })
                return null;

            var address = endpoint.Subscription?.GetValueOrDefault("channelUri")?.ToString() ?? endpoint.Address;
            if (address != channel.Uri)
                return null;

            // The server checks the subscription first, then endpoint metadata, then its default.
            var format = endpoint.Subscription?.GetValueOrDefault("notificationType")?.ToString();
            if (format is not ("toast" or "raw"))
                format = endpoint.Metadata?.GetValueOrDefault("notificationType")?.ToString();
            if (format is not ("toast" or "raw"))
                format = config.DefaultNotificationType;

            return format == "toast" ? channel.ExpiresAt ?? DateTimeOffset.MaxValue : null;
        }

        private static NotificationPreferences EnsurePreferenceDefaults(NotificationPreferences preferences)
        {
            foreach (var category in NotificationPreferenceCategories.SupportedBy(preferences)
                .Where(category => !preferences.Categories.ContainsKey(category)))
            {
                preferences.Categories[category] = new NotificationChannelPreference
                {
                    Toast = category == NotificationPreferenceCategories.Workflows
                };
            }

            return preferences;
        }

        private void UpsertNotificationLocked(NotificationItem notification, bool preserveExisting = false)
        {
            var existingIndex = _notifications.FindIndex(item => item.Id == notification.Id);
            if (existingIndex >= 0)
            {
                if (preserveExisting)
                    return;

                _notifications[existingIndex] = notification;
            }
            else
            {
                _notifications.Add(notification);
            }

            _notifications = _notifications.OrderByDescending(item => item.CreatedAt).ToList();
        }

        private static bool IsVideoResult(string type) => type is "media.video_saved" or "media.video_failed";

        private void MaybeShowToast(NotificationItem notification, bool isWindowActive, string? activeConversationId)
        {
            NotificationPreferences? preferences;
            lock (_syncRoot)
            {
                preferences = _preferences;
            }

            if (preferences == null)
            {
                return;
            }

            var category = GetNotificationPreferenceCategory(notification.Type);
            if (category == null
                || !preferences.Categories.TryGetValue(category, out var channelPreference)
                || !channelPreference.Toast)
            {
                return;
            }

            // If the desktop app is already focused on the same conversation, keep the event in the
            // notification feed but avoid showing an extra foreground banner or toast.
            if (isWindowActive
                && string.Equals(category, NotificationPreferenceCategories.ConversationResponses, StringComparison.Ordinal)
                && string.Equals(ResolveConversationId(notification), activeConversationId, StringComparison.Ordinal))
            {
                return;
            }

            if (isWindowActive)
            {
                _inAppNotificationService.Display(notification.Title);
                return;
            }

            _appNotificationService.ShowNotification(
                notification.Title,
                string.IsNullOrWhiteSpace(notification.Preview) ? notification.Title : notification.Preview,
                ResolveToastTarget(notification));
        }

        private static AppNotificationTarget ResolveToastTarget(NotificationItem notification)
        {
            if (notification.Type is "media.music_saved" or "media.music_failed")
                return new AppNotificationTarget("library", notification.SourceType == "media" ? notification.SourceId : null);

            if (notification.Action?.Type == "open_watcher" && (notification.Action.TargetId ?? notification.SourceId) is { } watcherId)
                return new AppNotificationTarget("watcher", watcherId);

            if (notification.Action?.Type == "open_workflow_run" && (notification.Action.TargetId ?? notification.SourceId) is { } runId)
                return new AppNotificationTarget("workflow_run", runId);

            var conversationId = ResolveConversationId(notification);
            return string.IsNullOrWhiteSpace(conversationId)
                ? AppNotificationTarget.NotificationsFeed
                : AppNotificationTarget.Conversation(conversationId);
        }

        private bool ShowInsight(NotificationItem notification, bool isWindowActive)
        {
            if (!FirstPresentation(notification.Id))
                return false;

            const string message = "You have an update to review in Insights.";
            if (isWindowActive)
            {
                _inAppNotificationService.Display(message);
                return true;
            }

            var id = notification.Action?.TargetId;
            var target = notification.Action?.Type == "open_insight" && AppNotificationTarget.IsInsightId(id)
                ? new AppNotificationTarget("insight", id)
                : AppNotificationTarget.InsightsInbox;

            _appNotificationService.ShowNotification("GAIA", message, target with { NotificationId = notification.Id });
            return true;
        }

        private static string? ResolveConversationId(NotificationItem notification)
        {
            var action = notification.Action;
            if (string.Equals(action?.Type, "open_conversation", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(action?.TargetId))
            {
                return action.TargetId;
            }

            if (notification.Metadata?.TryGetValue("conversationId", out var metadataConversationId) == true
                && metadataConversationId is string conversationId
                && !string.IsNullOrWhiteSpace(conversationId))
            {
                return conversationId;
            }

            return !string.IsNullOrWhiteSpace(notification.SourceId) ? notification.SourceId : null;
        }

        private static string? GetNotificationPreferenceCategory(string notificationType)
        {
            if (notificationType == "workflow.notification") return NotificationPreferenceCategories.Workflows;
            if (notificationType.StartsWith("watcher.", StringComparison.Ordinal)) return NotificationPreferenceCategories.Watchers;

            if (notificationType.StartsWith("scheduled_task.", StringComparison.Ordinal) ||
                notificationType is "media.music_saved" or "media.music_failed")
            {
                return NotificationPreferenceCategories.ScheduledTasks;
            }

            if (notificationType.StartsWith("security.", StringComparison.Ordinal))
            {
                return NotificationPreferenceCategories.Security;
            }

            if (notificationType.StartsWith("account_access_recovery.", StringComparison.Ordinal))
            {
                return NotificationPreferenceCategories.AccountRecovery;
            }

            if (notificationType.StartsWith("integration.", StringComparison.Ordinal))
            {
                return NotificationPreferenceCategories.Integrations;
            }

            if (notificationType.StartsWith("conversation_response.", StringComparison.Ordinal)
                || notificationType.StartsWith("conversation_responses.", StringComparison.Ordinal))
            {
                return NotificationPreferenceCategories.ConversationResponses;
            }

            if (notificationType.StartsWith("connected_device.event_rule.", StringComparison.Ordinal))
            {
                return NotificationPreferenceCategories.DeviceRules;
            }

            return null;
        }

        private string GetOrCreateDeviceId()
        {
            var existing = _userSettingsService.Get<string>(UserSettings.SessionDeviceId, string.Empty);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                return existing;
            }

            var created = Guid.NewGuid().ToString();
            _userSettingsService.Set(UserSettings.SessionDeviceId, created);
            return created;
        }

        private void RaiseStateChanged()
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
