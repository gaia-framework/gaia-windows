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

            var values = arguments
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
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
    }
}
