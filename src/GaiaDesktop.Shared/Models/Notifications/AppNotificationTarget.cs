using System.Text.Json;
using Gaia.Sdk.Contracts.Models.Notifications;

namespace GaiaDesktop.Shared.Models.Notifications
{
    public sealed record AppNotificationTarget(string Kind, string? TargetId = null)
    {
        public static AppNotificationTarget NotificationsFeed { get; } = new("notifications");

        public static AppNotificationTarget InsightsInbox { get; } = new("insights");

        public string? NotificationId { get; init; }

        public static AppNotificationTarget Conversation(string conversationId) =>
            new("conversation", conversationId);

        public static bool IsInsightId(string? id) =>
            id is { Length: > 0 and <= 160 } && id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');

        internal static AppNotificationTarget? FromLibraryHref(string? url)
        {
            if (url == "/library") return new("library");
            if (url == null || !(url.StartsWith("/library?music=", StringComparison.Ordinal) ||
                url.StartsWith("/library?video=", StringComparison.Ordinal))) return null;

            var id = Uri.UnescapeDataString(url[(url.IndexOf('=') + 1)..]);
            return id is { Length: > 0 and <= 160 } && id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
                ? new("library", id) : null;
        }

        public bool MatchesActivity(string? owner, IEnumerable<NotificationItem> items) =>
            Kind == "activity" && !string.IsNullOrEmpty(owner) && Guid.TryParseExact(TargetId, "D", out _) &&
            IsInsightId(NotificationId) && items.Any(item => item.Id == NotificationId && item.UserId == owner &&
                item is { Archived: false, Type: "activity.updated", Action.Type: "open_activity" } &&
                item.Action.TargetId == TargetId);

        public string ToArguments()
        {
            var arguments = $"kind={Uri.EscapeDataString(Kind)}";
            if (!string.IsNullOrWhiteSpace(TargetId))
                arguments += $"&targetId={Uri.EscapeDataString(TargetId)}";

            if (!string.IsNullOrWhiteSpace(NotificationId))
                arguments += $"&notificationId={Uri.EscapeDataString(NotificationId)}";

            return arguments;
        }

        public static AppNotificationTarget Parse(string? arguments)
        {
            if (string.IsNullOrWhiteSpace(arguments))
            {
                return NotificationsFeed;
            }

            if (arguments.StartsWith('{'))
            {
                return ParsePushPayload(arguments);
            }

            // AppNotificationBuilder uses semicolons; ToArguments uses the URI query convention.
            var separator = arguments.Contains(';') ? ';' : '&';
            var values = arguments
                .Split(separator, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .Where(parts => parts.Length == 2)
                .GroupBy(parts => Uri.UnescapeDataString(parts[0]), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() == 1)
                .Select(group => group.First())
                .ToDictionary(
                    parts => Uri.UnescapeDataString(parts[0]),
                    parts => Uri.UnescapeDataString(parts[1]),
                    StringComparer.OrdinalIgnoreCase);

            return new AppNotificationTarget(
                values.GetValueOrDefault("kind") ?? NotificationsFeed.Kind,
                values.GetValueOrDefault("targetId"))
            {
                NotificationId = values.GetValueOrDefault("notificationId")
            };
        }

        private static bool IsMediaPush(JsonElement type) =>
            type.ValueKind == JsonValueKind.Undefined ||
            (type.ValueKind == JsonValueKind.String && type.GetString() is
                "media.music_saved" or "media.music_failed" or "media.video_saved" or "media.video_failed");

        private static AppNotificationTarget ParsePushPayload(string arguments)
        {
            try
            {
                using var payload = JsonDocument.Parse(arguments);
                if (payload.RootElement.ValueKind != JsonValueKind.Object ||
                    !payload.RootElement.TryGetProperty("url", out var value) ||
                    value.ValueKind != JsonValueKind.String || value.GetString() is not { } url) return NotificationsFeed;

                return ParsePushTarget(payload.RootElement, url);
            }
            catch (JsonException)
            {
                return NotificationsFeed;
            }
        }

        private static AppNotificationTarget ParseAutomationTarget(string url)
        {
            const string prefix = "/watchers?watcher=";
            const string workflowPrefix = "/workflow-executions/";
            if (url.StartsWith(workflowPrefix, StringComparison.Ordinal) && Guid.TryParseExact(url[workflowPrefix.Length..], "D", out var runId))
                return new AppNotificationTarget("workflow_run", runId.ToString());
            if (!url.StartsWith(prefix, StringComparison.Ordinal)) return NotificationsFeed;

            var id = url[prefix.Length..];
            if (id.Length is > 0 and <= 160 && id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
                return new AppNotificationTarget("watcher", id);

            return NotificationsFeed;
        }

        private static AppNotificationTarget ParseInsightPush(JsonElement root, string url, bool insightNotice)
        {
            const string insightPrefix = "/insights/";
            if (!insightNotice && root.TryGetProperty("notificationType", out _))
                return NotificationsFeed;

            var notificationId = root.TryGetProperty("notificationId", out var notice)
                && notice.ValueKind == JsonValueKind.String ? notice.GetString() : null;
            if (url == "/insights")
                return InsightsInbox with { NotificationId = notificationId };

            if (url.StartsWith(insightPrefix, StringComparison.Ordinal) && IsInsightId(url[insightPrefix.Length..]))
                return new AppNotificationTarget("insight", url[insightPrefix.Length..]) { NotificationId = notificationId };

            return NotificationsFeed;
        }

        private static AppNotificationTarget ParsePushTarget(JsonElement root, string url)
        {
            const string insightPrefix = "/insights/";
            var insightNotice = root.TryGetProperty("notificationType", out var type)
                && type.ValueKind == JsonValueKind.String && type.GetString() == "insight.available";
            if (insightNotice || url == "/insights" || url.StartsWith(insightPrefix, StringComparison.Ordinal))
                return ParseInsightPush(root, url, insightNotice);

            const string activityPrefix = "/activity/";
            if (url.StartsWith(activityPrefix, StringComparison.Ordinal) &&
                Guid.TryParseExact(url[activityPrefix.Length..], "D", out var assignment) &&
                type.ValueKind == JsonValueKind.String && type.GetString() == "activity.updated" &&
                root.TryGetProperty("notificationId", out var activityId) &&
                activityId.ValueKind == JsonValueKind.String && IsInsightId(activityId.GetString()))
                return new AppNotificationTarget("activity", assignment.ToString()) { NotificationId = activityId.GetString() };

            if (FromLibraryHref(url) is { } library)
                return IsMediaPush(type) ? library : NotificationsFeed;

            return ParseAutomationTarget(url);
        }
    }
}
