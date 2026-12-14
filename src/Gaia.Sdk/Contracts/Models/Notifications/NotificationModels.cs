using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Notifications
{
    public static class NotificationPreferenceCategories
    {
        public const string ScheduledTasks = "scheduled_tasks";
        public const string Security = "security";
        public const string AccountRecovery = "account_recovery";
        public const string Integrations = "integrations";
        public const string ConversationResponses = "conversation_responses";
        public const string Insights = "insights";
        public const string Watchers = "watchers";
        public const string Workflows = "workflows";
        public const string DeviceRules = "device_rules";

        public static readonly string[] All =
        {
            ScheduledTasks,
            Security,
            AccountRecovery,
            Integrations,
            ConversationResponses,
            DeviceRules,
            Watchers,
            Workflows,
            Insights,
        };

        // Older servers reject unknown preference keys.
        public static IEnumerable<string> SupportedBy(NotificationPreferences? preferences) =>
            All.Where(key => key != Insights || preferences?.Categories.ContainsKey(key) == true);
    }

    public static class NotificationPushProviders
    {
        public const string WebPush = "web_push";
        public const string Apns = "apns";
        public const string WindowsPush = "windows_push";
    }

    public static class NotificationPushDeviceTypes
    {
        public const string Browser = "browser";
        public const string Desktop = "desktop";
        public const string Ios = "ios";
        public const string Android = "android";
    }

    public class NotificationAction
    {
        public string Type { get; set; } = string.Empty;
        public string? TargetId { get; set; }
        public string? Href { get; set; }
        public string? Label { get; set; }
        public Dictionary<string, object?>? Data { get; set; }
    }

    public class NotificationItem
    {
        public string Id { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Preview { get; set; } = string.Empty;
        public string? Body { get; set; }
        public bool Read { get; set; }
        public bool Archived { get; set; }
        public string Priority { get; set; } = "normal";
        public NotificationAction? Action { get; set; }
        public string? SourceType { get; set; }
        public string? SourceId { get; set; }
        public Dictionary<string, object?>? Metadata { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public DateTimeOffset? ReadAt { get; set; }
        public DateTimeOffset? ArchivedAt { get; set; }
    }

    public class NotificationChannelPreference
    {
        public bool Toast { get; set; }
        public bool Push { get; set; }
    }

    public class NotificationPreferences
    {
        public string UserId { get; set; } = string.Empty;
        public Dictionary<string, NotificationChannelPreference> Categories { get; set; } = new();
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public class NotificationPushEndpoint
    {
        public string Id { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string Provider { get; set; } = string.Empty;
        public string DeviceType { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public Dictionary<string, object?> Subscription { get; set; } = new();
        public string? UserAgent { get; set; }
        public Dictionary<string, object?>? Metadata { get; set; }
        public string Status { get; set; } = string.Empty;
        public int FailureCount { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public DateTimeOffset LastSeenAt { get; set; }
        public DateTimeOffset? LastDeliveredAt { get; set; }
        public DateTimeOffset? LastFailureAt { get; set; }
        public string? LastFailureReason { get; set; }
    }

    public class NotificationPushConfig
    {
        public List<string> SupportedProviders { get; set; } = new();
        public NotificationWebPushConfig WebPush { get; set; } = new();
        public NotificationApnsPushConfig Apns { get; set; } = new();
        public NotificationWindowsPushConfig Windows { get; set; } = new();
    }

    public class NotificationWebPushConfig
    {
        public bool Enabled { get; set; }
        public string? PublicKey { get; set; }
        public string ServiceWorkerPath { get; set; } = "/push-sw.js";
    }

    public class NotificationApnsPushConfig
    {
        public bool Enabled { get; set; }
    }

    public class NotificationWindowsPushConfig
    {
        public bool Enabled { get; set; }
        public string DefaultNotificationType { get; set; } = "toast";
    }

    public class NotificationListResponse
    {
        public List<NotificationItem> Notifications { get; set; } = new();
        public int UnreadCount { get; set; }
        public HydrationContinuation Continuation { get; set; } = new();
    }

    public class MarkAllNotificationsReadResponse
    {
        public int UpdatedCount { get; set; }
        public int UnreadCount { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public class HydrationContinuation
    {
        public UserEventContinuation UserEvents { get; set; } = new();
    }

    public class UserEventContinuation
    {
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long Cursor { get; set; }
    }

    public class UpdateNotificationPreferencesRequest
    {
        public Dictionary<string, NotificationChannelPreference> Categories { get; set; } = new();
    }

    public class RegisterNotificationPushEndpointRequest
    {
        public string Provider { get; set; } = string.Empty;
        public string DeviceType { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public Dictionary<string, object?> Subscription { get; set; } = new();
        public string? UserAgent { get; set; }
        public Dictionary<string, object?>? Metadata { get; set; }
    }

    public class WindowsPushChannelInfo
    {
        public string Uri { get; set; } = string.Empty;
        public DateTimeOffset? ExpiresAt { get; set; }
    }
}
