using System.Text.Json;

namespace GaiaDesktop.Shared.Models.Notifications
{
    public sealed record AppNotificationTarget(string Kind, string? TargetId = null)
    {
        public static AppNotificationTarget NotificationsFeed { get; } = new("notifications");

        public static AppNotificationTarget Conversation(string conversationId) =>
            new("conversation", conversationId);

        public string ToArguments()
        {
            var arguments = $"kind={Uri.EscapeDataString(Kind)}";
            return string.IsNullOrWhiteSpace(TargetId)
                ? arguments
                : $"{arguments}&targetId={Uri.EscapeDataString(TargetId)}";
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
                .ToDictionary(
                    parts => Uri.UnescapeDataString(parts[0]),
                    parts => Uri.UnescapeDataString(parts[1]),
                    StringComparer.OrdinalIgnoreCase);

            return new AppNotificationTarget(
                values.GetValueOrDefault("kind") ?? NotificationsFeed.Kind,
                values.GetValueOrDefault("targetId"));
        }

        private static AppNotificationTarget ParsePushPayload(string arguments)
        {
            const string prefix = "/watchers?watcher=";
            try
            {
                using var payload = JsonDocument.Parse(arguments);
                if (!payload.RootElement.TryGetProperty("url", out var value) ||
                    value.ValueKind != JsonValueKind.String || value.GetString() is not { } url) return NotificationsFeed;

                const string workflowPrefix = "/workflow-executions/";
                if (url.StartsWith(workflowPrefix, StringComparison.Ordinal) && Guid.TryParseExact(url[workflowPrefix.Length..], "D", out var runId))
                    return new AppNotificationTarget("workflow_run", runId.ToString());
                if (!url.StartsWith(prefix, StringComparison.Ordinal)) return NotificationsFeed;

                var id = url[prefix.Length..];
                if (id.Length is > 0 and <= 160 && id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
                    return new AppNotificationTarget("watcher", id);
            }
            catch (JsonException)
            {
                return NotificationsFeed;
            }

            return NotificationsFeed;
        }
    }
}
