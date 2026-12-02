using Gaia.Sdk.Contracts.Models.Notifications;

namespace Gaia.Sdk.Notifications;

public interface INotificationsClient
{
    Task<NotificationPushConfig> GetPushConfigAsync(CancellationToken cancellationToken = default);

    Task<NotificationPreferences> GetPreferencesAsync(CancellationToken cancellationToken = default);

    Task<NotificationListResponse> ListNotificationsAsync(bool includeArchived = false, CancellationToken cancellationToken = default);

    Task<NotificationItem> MarkAsReadAsync(string notificationId, CancellationToken cancellationToken = default);

    Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default);

    Task<NotificationItem> MarkAsUnreadAsync(string notificationId, CancellationToken cancellationToken = default);

    Task<NotificationItem> ArchiveAsync(string notificationId, CancellationToken cancellationToken = default);

    Task DeleteAsync(string notificationId, CancellationToken cancellationToken = default);

    Task<NotificationPreferences> UpdatePreferencesAsync(UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationPushEndpoint>> GetPushEndpointsAsync(CancellationToken cancellationToken = default);

    Task UnregisterPushEndpointAsync(string provider, string deviceId, CancellationToken cancellationToken = default);

    Task<NotificationPushEndpoint?> RegisterPushEndpointAsync(RegisterNotificationPushEndpointRequest request, CancellationToken cancellationToken = default);
}
