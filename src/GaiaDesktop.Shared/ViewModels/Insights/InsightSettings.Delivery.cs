using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightSettings
{
    private readonly Func<DateTimeOffset> now;

    public bool HasAvailability => original.RespectAvailability.HasValue;

    public bool RespectAvailability { get; set; }

    public bool HasFocus => original.HasFocusUntil;

    public int FocusChoice { get; set; }

    public string[] FocusChoices { get; } = ["Off", "For 1 hour", "For 4 hours", "Until midnight in your Insights time zone"];

    public int NotificationCeiling { get; }

    public string NotificationLimitNote => original.DailyLimit > NotificationCeiling
        ? $"Your server now allows {NotificationCeiling} interruptions per day. Saving applies that maximum unless you choose a lower limit."
        : $"Choose up to {NotificationCeiling} interruptions per day. Zero keeps updates in your inbox without alerts or voice offers.";

    internal static int Limit(int? ceiling) => ceiling is >= 0 and <= 100 ? ceiling.Value : 100;

    public static bool SuppressInterruptions(InsightStatus service, InsightPreferences preferences, Insight? alert = null) =>
        service.Shadow || preferences.Shadow == true || service.NotificationCeiling == 0 ||
        preferences.DailyLimit < 1 || preferences.FocusUntil > service.ServerTime ||
        (IsQuiet(preferences, service.ServerTime) && !CanInterruptQuiet(service, preferences, alert));

    private static bool CanInterruptQuiet(InsightStatus service, InsightPreferences preferences, Insight? alert) =>
        service.ReliabilityEnabled == true && preferences.Reliability?.CriticalQuiet == true &&
        alert is { Priority: "critical", Classification: not "suggestion", Delivery.NotificationId: not null } &&
        TimeZoneInfo.TryFindSystemTimeZoneById(preferences.TimeZone, out _);

    private DateTimeOffset? ResolveFocus()
    {
        var current = now();
        return FocusChoice switch
        {
            0 => null,
            1 => current.AddHours(1),
            2 => current.AddHours(4),
            3 => Tomorrow(current, TimeZoneInfo.FindSystemTimeZoneById(TimeZone.Trim())),
            4 when original.FocusUntil.HasValue => original.FocusUntil > current ? original.FocusUntil : null,
            _ => throw new ArgumentException("Choose how long to pause alerts in Availability.")
        };
    }

    private static DateTimeOffset Tomorrow(DateTimeOffset current, TimeZoneInfo zone)
    {
        var midnight = TimeZoneInfo.ConvertTime(current, zone).Date.AddDays(1);
        while (zone.IsInvalidTime(midnight))
            midnight = midnight.AddMinutes(1);

        return TimeZoneInfo.ConvertTimeToUtc(midnight, zone);
    }
}
