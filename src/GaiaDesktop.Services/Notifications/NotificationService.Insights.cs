using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Notifications;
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

            var (eligible, current) = await VerifyInsightDeliveryAsync(item.Action?.TargetId, id, status, settings, timeout.Token);
            if (!eligible)
                return;

            bool SessionMatches() => MatchesPermissionSnapshot(version, server, generation, token);

            var receipt = Task.CompletedTask;
            await _dispatcher.RunOnUIThreadAsync(() =>
            {
                receipt = PresentVerifiedInsight(item, current, fromPush, canToast, canPush, SessionMatches, timeout.Token);
            });

            await receipt;
        }
        catch (Exception)
        {
            _loggerService.Warn("A Windows Insights alert could not be verified. Refresh the inbox.");
        }
    }

    private Task PresentVerifiedInsight(NotificationItem item, Insight? current, bool fromPush,
        bool canToast, bool canPush, Func<bool> sessionMatches, CancellationToken token)
    {
        var id = item.Id;
        if (!sessionMatches())
            return Task.CompletedTask;

        if (fromPush)
            ApplyCreated(item, replayed: true, isWindowActive: false, activeConversationId: null);

        // Window focus can change during verification. A live event must never use
        // the in-app grant to generate an OS notification in the background.
        var foreground = _appNotificationService.IsWindowActive;
        if (!(foreground ? canToast : canPush))
            return Task.CompletedTask;

        if (ShowInsight(item, foreground) && current is { Delivery.NotificationId: { } active } &&
            active == id && Guid.TryParse(id, out var notificationId) && sessionMatches())
            return _insights!.ConfirmReceiptAsync(current.Id, current.Revision, notificationId, token);

        return Task.CompletedTask;
    }

    private async Task<(bool Eligible, Insight? Current)> VerifyInsightDeliveryAsync(string? target, string id,
        InsightStatus status, InsightPreferences settings, CancellationToken token)
    {
        Insight? current = null;
        if (target != null)
        {
            if (!AppNotificationTarget.IsInsightId(target))
                return (false, null);

            current = await _insights!.GetAsync(target, token);
            if (current.Id != target || !InsightPush.IsCurrent(current, status.ServerTime, settings, id) ||
                (current.Delivery?.NotificationId is { } activeId && activeId != id))
                return (false, null);
        }
        else if (!(await _insights!.BriefingAsync(token: token)).Items.Any(row => InsightPush.IsCurrent(row, status.ServerTime)))
            return (false, null);

        if (InsightSettings.SuppressInterruptions(status, settings, current))
            return (false, null);

        return (true, current);
    }

    private bool MatchesPermissionSnapshot(long version, string? server, long? generation, string token)
    {
        return version == Interlocked.Read(ref permissionVersion) &&
            server == _endpoint?.ApiBaseUrl && generation == _authorization?.AuthorizationGeneration &&
            token == _tokenStorageService.GetToken() && !_tokenStorageService.IsTokenExpired();
    }
}
