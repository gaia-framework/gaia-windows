using Gaia.Sdk.Contracts.Models.Notifications;
using GaiaDesktop.Shared.Models.Notifications;

namespace GaiaDesktop.Services.Notifications;

public partial class NotificationService
{
    private readonly Queue<string> _presentedVideoIds = new();

    public void PresentVideoResult(VideoResultAlert alert, string? notificationId, bool deliveryFailed = false) =>
        ShowVideoResult(alert, notificationId, deliveryFailed, null);

    private void ShowVideoResult(VideoResultAlert alert, string? notificationId, bool deliveryFailed, bool? isWindowActive)
    {
        if (!ClaimVideoAlert(notificationId, deliveryFailed))
            return;

        try
        {
            var title = deliveryFailed ? $"{alert.Title}. The notification could not be delivered." : alert.Title;
            if (isWindowActive ?? _appNotificationService.IsWindowActive)
                _inAppNotificationService.Display(title);
            else
                _appNotificationService.ShowNotification(title, alert.Preview, new AppNotificationTarget("library", alert.MediaId),
                    allowWhenUnfocused: true);
        }
        catch (Exception ex)
        {
            // A desktop notification failure must not turn a saved video into a failed render.
            _loggerService.Error(ex, "Could not display the video notification.");
        }
    }

    private bool ClaimVideoAlert(string? id, bool deliveryFailed)
    {
        lock (_syncRoot)
        {
            if (!deliveryFailed)
            {
                // The HTTP receipt and the live event can race, even across a feed refresh.
                if (string.IsNullOrWhiteSpace(id) || _presentedVideoIds.Contains(id))
                    return false;
                if (_presentedVideoIds.Count >= 512)
                    _presentedVideoIds.Dequeue();
                _presentedVideoIds.Enqueue(id);
                if (_notifications.Any(item => item.Id == id && (item.Read || item.Archived)))
                    return false;
            }

            var preference = _preferences?.Categories.GetValueOrDefault(NotificationPreferenceCategories.ScheduledTasks);
            if (preference is not { Toast: true })
                return false;

            // Only an active toast channel can already have presented this result through Windows push.
            return deliveryFailed || !preference.Push || !(_windowsToastUntil > DateTimeOffset.UtcNow);
        }
    }
}
