using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.ViewModels.Activity;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightSettings
{
    private readonly Func<DateTimeOffset> now;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAssignmentSettings))]
    public partial AssignmentSettings? Assignments { get; internal set; }

    public bool HasAssignmentSettings => Assignments != null;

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
        PausedDelivery(service, preferences) ||
        (IsQuiet(preferences, service.ServerTime) && !(AllowsQuietOverride(service, preferences) &&
            alert is { Priority: "critical", Classification: not "suggestion", Delivery.NotificationId: not null }));

    // An announcement contains no item details. Only the server can verify its urgency.
    public static bool CanRequestVoiceOffer(InsightStatus service, InsightPreferences preferences) =>
        service.Available && service.VoiceEnabled != false && preferences.Enabled && !preferences.Paused &&
        preferences.Voice && preferences.Level != "minimal" && !PausedDelivery(service, preferences) &&
        (!IsQuiet(preferences, service.ServerTime) || AllowsQuietOverride(service, preferences));

    private static bool PausedDelivery(InsightStatus service, InsightPreferences preferences) =>
        service.Shadow || preferences.Shadow == true || service.NotificationCeiling == 0 ||
        preferences.DailyLimit < 1 || preferences.FocusUntil > service.ServerTime;

    private static bool AllowsQuietOverride(InsightStatus service, InsightPreferences preferences) =>
        service.ReliabilityEnabled == true && preferences.Reliability?.CriticalQuiet == true &&
        InsightTimeZoneEditor.Resolve(preferences.TimeZone) != null;

    private DateTimeOffset? ResolveFocus()
    {
        var current = now();
        return FocusChoice switch
        {
            0 => null,
            1 => current.AddHours(1),
            2 => current.AddHours(4),
            3 => Tomorrow(current, ZoneEditor.Zone ?? throw new ArgumentException(ZoneEditor.Error)),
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
