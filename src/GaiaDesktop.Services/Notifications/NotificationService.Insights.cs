using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Services.Notifications;

public partial class NotificationService
{
    private readonly HashSet<string> presentedInsights = new(StringComparer.Ordinal);
    private readonly InsightsClient? _insights;
    private long permissionVersion;

    public event Action<InsightChange>? InsightsChanged;

    public void InvalidateInsights(InsightChange change)
    {
        if (change is InsightChange.Preferences or InsightChange.Withdrawal)
            Interlocked.Increment(ref permissionVersion);

        InsightsChanged?.Invoke(change);
    }

    private bool FirstPresentation(string id)
    {
        lock (_syncRoot)
        {
            if (presentedInsights.Count >= 512)
                presentedInsights.Clear();

            return presentedInsights.Add(id);
        }
    }

    private void OnInsightReceived(string id) => _ = VerifyInsightAsync(id, isWindowActive: false, push: true);

    private async Task VerifyInsightAsync(string id, bool isWindowActive, bool push)
    {
        try
        {
            var token = _tokenStorageService.GetToken();
            var version = Interlocked.Read(ref permissionVersion);
            if (string.IsNullOrWhiteSpace(token) || _dispatcher == null || _insights == null)
                return;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var preferences = await _notificationsClient.GetPreferencesAsync(timeout.Token);
            var feed = await _notificationsClient.ListNotificationsAsync(false, timeout.Token);
            var item = feed.Notifications.FirstOrDefault(entry => entry.Id == id);
            if (item == null || !InsightPush.Eligible(preferences, item, DateTimeOffset.UtcNow, push))
                return;

            var status = await _insights.GetStatusAsync(timeout.Token);
            if (!status.Available || status.Shadow || status.NotificationsEnabled == false)
                return;

            var settings = await _insights.GetPreferencesAsync(timeout.Token);
            if (!settings.Enabled || settings.Paused || settings.DailyLimit < 1 || InsightSettings.IsQuiet(settings, status.ServerTime)
                || !(push ? settings.Push : settings.Toast))
                return;

            if (item.Action?.TargetId is { } target)
            {
                if (!AppNotificationTarget.IsInsightId(target))
                    return;

                var current = await _insights.GetAsync(target, timeout.Token);
                if (current.Id != target || !InsightPush.IsCurrent(current, status.ServerTime))
                    return;
            }
            else if (!(await _insights.BriefingAsync(token: timeout.Token)).Items.Any(row => InsightPush.IsCurrent(row, status.ServerTime)))
                return;

            await _dispatcher.RunOnUIThreadAsync(() =>
            {
                if (version != Interlocked.Read(ref permissionVersion) ||
                    token != _tokenStorageService.GetToken() || _tokenStorageService.IsTokenExpired())
                    return;

                if (push)
                    ApplyCreated(item, replayed: true, isWindowActive: false, activeConversationId: null);
                ShowInsight(item, isWindowActive);
            });
        }
        catch (Exception)
        {
            _loggerService.Warn("A Windows Insights alert could not be verified. Refresh the inbox.");
        }
    }
}
