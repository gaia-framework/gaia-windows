using Gaia.Sdk.Contracts.Models.Notifications;
using GaiaDesktop.Shared.Models.Notifications;

namespace GaiaDesktop.Shared.Services.Notifications
{
    public interface INotificationService
    {
        event EventHandler? StateChanged;

        IReadOnlyList<NotificationItem> Notifications { get; }

        NotificationPreferences? Preferences { get; }

        NotificationPushConfig? PushConfig { get; }

        int UnreadCount { get; }

        long UserEventCursor { get; }

        bool IsInitialized { get; }

        void PresentVideoResult(VideoResultAlert alert, string? notificationId, bool deliveryFailed = false);

        Task EnsureInitializedAsync(CancellationToken cancellationToken = default);

        Task RefreshAsync(bool includeArchived = false, CancellationToken cancellationToken = default);

        Task MarkAllAsReadAsync(CancellationToken cancellationToken = default);

        Task MarkAsReadAsync(string notificationId, CancellationToken cancellationToken = default);

        Task MarkAsUnreadAsync(string notificationId, CancellationToken cancellationToken = default);

        Task ArchiveAsync(string notificationId, CancellationToken cancellationToken = default);

        Task DeleteAsync(string notificationId, CancellationToken cancellationToken = default);

        Task UpdatePreferencesAsync(UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default);

        void ApplyCreated(NotificationItem notification, bool replayed, bool isWindowActive, string? activeConversationId);

        void ApplyUpdated(NotificationItem notification);

        void ApplyAllRead(DateTimeOffset updatedAt, int unreadCount);

        void ApplyReadState(string notificationId, bool isRead, DateTimeOffset updatedAt);

        void ApplyArchivedState(string notificationId, bool isArchived, DateTimeOffset updatedAt);

        void ApplyDeleted(string notificationId);

        void Reset();
    }
}
