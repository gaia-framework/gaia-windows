using Gaia.Sdk.Core;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Services.Notifications;

public partial class NotificationService
{
    private readonly HashSet<string> presentedInsights = new(StringComparer.Ordinal);
    private readonly InsightsClient? _insights;
    private readonly IGaiaEndpointProvider? _endpoint;
    private readonly IGaiaAuthorizationNotifications? _authorization;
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

    private Task OnInsightReceived(string id) => VerifyInsightAsync(id, isWindowActive: false, push: true);

    private async Task VerifyInsightAsync(string id, bool isWindowActive, bool push)
    {
        try
        {
            var token = _tokenStorageService.GetToken();
            var server = _endpoint?.ApiBaseUrl;
            var generation = _authorization?.AuthorizationGeneration;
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
            if (!settings.Enabled || settings.Paused || !(push ? settings.Push : settings.Toast))
                return;

            Insight? current = null;
            if (item.Action?.TargetId is { } target)
            {
                if (!AppNotificationTarget.IsInsightId(target))
                    return;

                current = await _insights.GetAsync(target, timeout.Token);
                if (current.Id != target || !InsightPush.IsCurrent(current, status.ServerTime, settings, id) ||
                    (current.Delivery?.NotificationId is { } activeId && activeId != id))
                    return;
            }
            else if (!(await _insights.BriefingAsync(token: timeout.Token)).Items.Any(row => InsightPush.IsCurrent(row, status.ServerTime)))
                return;

            if (InsightSettings.SuppressInterruptions(status, settings, current))
                return;

            bool SessionMatches() => version == Interlocked.Read(ref permissionVersion) &&
                server == _endpoint?.ApiBaseUrl && generation == _authorization?.AuthorizationGeneration &&
                token == _tokenStorageService.GetToken() && !_tokenStorageService.IsTokenExpired();

            var shown = false;
            await _dispatcher.RunOnUIThreadAsync(() =>
            {
                if (!SessionMatches())
                    return;

                if (push)
                {
                    ApplyCreated(item, replayed: true, isWindowActive: false, activeConversationId: null);
                    // A foreground alert requires the separate in-app toast grant. Let the
                    // live session present it so an earlier raw push cannot consume the ID.
                    if (_appNotificationService.IsWindowActive)
                        return;
                }
                shown = ShowInsight(item, isWindowActive);
            });

            if (shown && current?.Delivery?.NotificationId == id && current != null && SessionMatches() &&
                Guid.TryParse(id, out var notificationId))
                await _insights.ConfirmReceiptAsync(current.Id, current.Revision, notificationId, timeout.Token);
        }
        catch (Exception)
        {
            _loggerService.Warn("A Windows Insights alert could not be verified. Refresh the inbox.");
        }
    }
}
