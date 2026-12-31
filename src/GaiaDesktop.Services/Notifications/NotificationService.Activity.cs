using Gaia.Sdk.Activity;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.ViewModels.Insights;

namespace GaiaDesktop.Services.Notifications;

public partial class NotificationService
{
    private readonly ActivityClient? _activity;
    private long assignmentAlertVersion;

    public void InvalidateAssignmentAlerts() => Interlocked.Increment(ref assignmentAlertVersion);

    // A raw WNS message is a hint. Ignore the supplied text, destination and URL.
    private async Task OnAssignmentReceivedAsync(string id)
    {
        try
        {
            var token = _tokenStorageService.GetToken();
            var server = _endpoint?.ApiBaseUrl;
            var generation = _authorization?.AuthorizationGeneration;
            var version = Interlocked.Read(ref permissionVersion);
            var alertVersion = Interlocked.Read(ref assignmentAlertVersion);
            if (string.IsNullOrWhiteSpace(token) || _dispatcher == null || _insights == null || _activity == null)
                return;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var preferences = await _notificationsClient.GetPreferencesAsync(timeout.Token);
            if (!preferences.Categories.TryGetValue(NotificationPreferenceCategories.Insights, out var channel) ||
                !channel.Push)
                return;

            var feed = await _notificationsClient.ListNotificationsAsync(false, timeout.Token);
            var notice = feed.Notifications.FirstOrDefault(entry => entry.Id == id);
            var target = new AppNotificationTarget("activity", notice?.Action?.TargetId) { NotificationId = id };
            if (notice is not { Read: false, Action.TargetId: { } assignmentId } ||
                !target.MatchesActivity(preferences.UserId, [notice]))
                return;

            var status = await _insights.GetStatusAsync(timeout.Token);
            var settings = await _insights.GetPreferencesAsync(timeout.Token);
            if (!AllowsAssignment(notice, status, settings))
                return;

            var assignment = await _activity.GetAsync(assignmentId, timeout.Token);
            if (!MatchesAssignment(assignment, notice, settings))
                return;

            var state = await _activity.GetContinuityAsync(new(assignment.ProjectId), timeout.Token);
            if (ShouldSkipAssignment(state, assignment))
                return;

            await _dispatcher.RunOnUIThreadAsync(() =>
            {
                if (alertVersion != Interlocked.Read(ref assignmentAlertVersion) ||
                    version != Interlocked.Read(ref permissionVersion) || server != _endpoint?.ApiBaseUrl ||
                    generation != _authorization?.AuthorizationGeneration || token != _tokenStorageService.GetToken() ||
                    _tokenStorageService.IsTokenExpired() || _appNotificationService.IsWindowActive ||
                    Notifications.Any(row => row.Id == id && (row.Read || row.Archived)) || !FirstPresentation(id))
                    return;

                ApplyCreated(notice, replayed: true, isWindowActive: false, activeConversationId: null);
                _appNotificationService.ShowNotification("GAIA Activity", "An assignment has an update to review.", target);
            });
        }
        catch (Exception)
        {
            _loggerService.Warn("A Windows assignment alert could not be verified. Refresh Activity.");
        }
    }

    private static bool ShouldSkipAssignment(ActivityContinuity state, Assignment assignment)
    {
        return state.Alerts is not ("important" or "all") || state.Since >= assignment.Events[0].At ||
            state.Alerts == "important" && assignment is { Status: "completed", NeedsYou: false };
    }

    private static bool AllowsAssignment(NotificationItem notice, InsightStatus status, InsightPreferences settings) =>
        status.Available && status.NotificationsEnabled != false && settings is { Enabled: true, Paused: false, Push: true } &&
        !InsightSettings.SuppressInterruptions(status, settings) &&
        notice.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-15) && notice.CreatedAt <= DateTimeOffset.UtcNow.AddSeconds(30);

    private static bool MatchesAssignment(Assignment assignment, NotificationItem notice, InsightPreferences settings) =>
        assignment is { AssistantId: null, Source: "delegation" } && assignment.SourceId == notice.Action?.TargetId &&
        assignment.Id == assignment.SourceId && (assignment.NeedsYou || assignment.Status is "completed" or "failed") &&
        assignment.Events.Count > 0 && assignment.Events[0].At <= notice.CreatedAt &&
        (assignment.ProjectId == null || settings.Sources.Contains("project:" + assignment.ProjectId) &&
            settings.Reliability?.AlertProjects.Contains(assignment.ProjectId) == true);
}
