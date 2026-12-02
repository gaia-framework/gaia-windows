using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Notifications;

namespace Gaia.Sdk.Notifications;

public sealed class NotificationsClient : GaiaApiClient, INotificationsClient
{
    public NotificationsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public Task<NotificationPushConfig> GetPushConfigAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<NotificationPushConfig>("/notifications/push/config", cancellationToken);
    }

    public Task<NotificationPreferences> GetPreferencesAsync(CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<NotificationPreferences>("/notifications/preferences", cancellationToken);
    }

    public Task<NotificationListResponse> ListNotificationsAsync(bool includeArchived = false, CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<NotificationListResponse>($"/notifications?includeArchived={includeArchived.ToString().ToLowerInvariant()}", cancellationToken);
    }

    public Task<NotificationItem> MarkAsReadAsync(string notificationId, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<NotificationItem>(HttpMethod.Post, $"/notifications/{Uri.EscapeDataString(notificationId)}/read", null, cancellationToken);
    }

    public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<MarkAllNotificationsReadResponse>(HttpMethod.Post, "/notifications/read-all", null, cancellationToken);
    }

    public Task<NotificationItem> MarkAsUnreadAsync(string notificationId, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<NotificationItem>(HttpMethod.Post, $"/notifications/{Uri.EscapeDataString(notificationId)}/unread", null, cancellationToken);
    }

    public Task<NotificationItem> ArchiveAsync(string notificationId, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<NotificationItem>(HttpMethod.Post, $"/notifications/{Uri.EscapeDataString(notificationId)}/archive", null, cancellationToken);
    }

    public Task DeleteAsync(string notificationId, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Delete, $"/notifications/{Uri.EscapeDataString(notificationId)}", cancellationToken: cancellationToken);
    }

    public Task<NotificationPreferences> UpdatePreferencesAsync(UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<NotificationPreferences>(HttpMethod.Patch, "/notifications/preferences", request, cancellationToken);
    }

    public async Task<IReadOnlyList<NotificationPushEndpoint>> GetPushEndpointsAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetJsonOrDefaultAsync<NotificationPushEndpointsResponse>("/notifications/push/endpoints", cancellationToken);
        return response?.Endpoints ?? new List<NotificationPushEndpoint>();
    }

    public Task UnregisterPushEndpointAsync(string provider, string deviceId, CancellationToken cancellationToken = default)
    {
        var body = new { provider, deviceId };
        return SendForSuccessAsync(HttpMethod.Post, "/notifications/push/endpoints/unregister", body, cancellationToken);
    }

    public Task<NotificationPushEndpoint?> RegisterPushEndpointAsync(RegisterNotificationPushEndpointRequest request, CancellationToken cancellationToken = default)
    {
        return SendJsonOrDefaultAsync<NotificationPushEndpoint>(HttpMethod.Post, "/notifications/push/endpoints", request, cancellationToken);
    }

    private sealed class NotificationPushEndpointsResponse
    {
        public List<NotificationPushEndpoint> Endpoints { get; set; } = new();
    }
}
