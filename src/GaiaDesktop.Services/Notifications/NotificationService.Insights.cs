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

    private Task OnInsightReceived(string id) => VerifyInsightAsync(id, fromPush: true);

    private async Task VerifyInsightAsync(string id, bool fromPush)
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
            if (item == null)
                return;

            var now = DateTimeOffset.UtcNow;
            var canPush = InsightPush.Eligible(preferences, item, now);
            var canToast = !fromPush && InsightPush.Eligible(preferences, item, now, push: false);
            if (!canPush && !canToast)
                return;

            var status = await _insights.GetStatusAsync(timeout.Token);
            if (!status.Available || status.Shadow || status.NotificationsEnabled == false)
                return;

            var settings = await _insights.GetPreferencesAsync(timeout.Token);
            canPush &= settings.Push;
            canToast &= settings.Toast;
            if (!settings.Enabled || settings.Paused || (!canPush && !canToast))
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

            var receipt = Task.CompletedTask;
            await _dispatcher.RunOnUIThreadAsync(() =>
            {
                if (!SessionMatches())
                    return;

                if (fromPush)
                    ApplyCreated(item, replayed: true, isWindowActive: false, activeConversationId: null);

                // Window focus can change during verification. A live event must never use
                // the in-app grant to generate an OS notification in the background.
                var foreground = _appNotificationService.IsWindowActive;
                if (!(foreground ? canToast : canPush))
                    return;

                if (ShowInsight(item, foreground) && current is { Delivery.NotificationId: { } active } &&
                    active == id && Guid.TryParse(id, out var notificationId) && SessionMatches())
                    receipt = _insights.ConfirmReceiptAsync(current.Id, current.Revision, notificationId, timeout.Token);
            });

            await receipt;
        }
        catch (Exception)
        {
            _loggerService.Warn("A Windows Insights alert could not be verified. Refresh the inbox.");
        }
    }
}
