using System.Text.Json;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.Models.Notifications;

/// <summary>Raw WNS messages carry only a hint. Never display their text or follow their URL.</summary>
public static class InsightPush
{
    public static string? NotificationId(ReadOnlyMemory<byte> payload) => ReadId(payload, "insight.available");

    public static string? AssignmentNotificationId(ReadOnlyMemory<byte> payload) => ReadId(payload, "activity.updated");

    private static string? ReadId(ReadOnlyMemory<byte> payload, string expectedType)
    {
        if (payload.Length is 0 or > 8192)
            return null;

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("notificationType", out var type) ||
                type.ValueKind != JsonValueKind.String || type.GetString() != expectedType ||
                !data.TryGetProperty("notificationId", out var id) || id.ValueKind != JsonValueKind.String)
                return null;

            return AppNotificationTarget.IsInsightId(id.GetString()) ? id.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool IsCurrent(Insight item, DateTimeOffset now, InsightPreferences? preferences = null,
        string? notificationId = null) =>
        item.Delivery?.Acknowledged != true && CanOpen(item, item.Id, now, preferences) &&
        (!item.Read || (notificationId != null && item.Delivery?.NotificationId == notificationId &&
            AllowsReadAlert(item, preferences)));

    // A confirmed deadline entering its urgent window can have its first critical
    // delivery after it was read, even when the owner has disabled follow-ups.
    private static bool AllowsReadAlert(Insight item, InsightPreferences? preferences) =>
        item.Delivery?.Protected == true || (item.Priority == "critical" &&
            (preferences?.Reliability?.RetryLimit > 0 ||
             item is { Kind: "commitment", Urgent: true, ConfirmedDueAt: not null, Delivery.CanProtect: true }));

    // An alert may revisit a read item. Projects require both source and delivery permission.
    public static bool CanOpen(Insight item, string targetId, DateTimeOffset now, InsightPreferences? preferences = null) =>
        item.Id == targetId && item is { State: "active", AssistantId: null } && item.ExpiresAt > now &&
        (item.ProjectId == null || (preferences is { Enabled: true, Paused: false, Shadow: not true } &&
            preferences.Sources.Contains("project:" + item.ProjectId) &&
            preferences.Reliability?.AlertProjects.Contains(item.ProjectId) == true));

    public static bool MatchesActivation(AppNotificationTarget target, string? owner, IEnumerable<NotificationItem> feed)
    {
        if (string.IsNullOrWhiteSpace(owner) || !AppNotificationTarget.IsInsightId(target.NotificationId))
            return false;

        var valid = target.Kind == "insights" && target.TargetId == null ||
            target.Kind == "insight" && AppNotificationTarget.IsInsightId(target.TargetId);

        return valid && feed.Any(item => item.Id == target.NotificationId && item.UserId == owner &&
            item is { Type: "insight.available", Archived: false, Action.Type: "open_insight" } &&
            item.Action.TargetId == target.TargetId);
    }

    public static bool Eligible(NotificationPreferences preferences, NotificationItem item, DateTimeOffset now, bool push = true)
    {
        if (!preferences.Categories.TryGetValue(NotificationPreferenceCategories.Insights, out var channel) ||
            !(push ? channel.Push : channel.Toast))
            return false;

        return !string.IsNullOrEmpty(preferences.UserId) && item.UserId == preferences.UserId &&
            item is { Type: "insight.available", Read: false, Archived: false, Action.Type: "open_insight" } &&
            item.CreatedAt <= now.AddSeconds(30) && item.CreatedAt > now.AddMinutes(-15);
    }
}
