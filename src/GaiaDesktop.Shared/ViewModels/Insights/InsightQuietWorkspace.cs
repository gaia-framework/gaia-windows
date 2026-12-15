using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed record InsightDeliverySummary(int Eligible, IReadOnlyList<InsightQuietReason> Reasons)
{
    public string Headline => Eligible switch
    {
        0 => "No updates could interrupt you now",
        1 => "1 update could interrupt you now",
        _ => $"{Eligible} updates could interrupt you now"
    };

    public IReadOnlyList<string> Explanations => Reasons.Select(reason => reason.Count switch
    {
        1 => $"{reason.Label.TrimEnd('.')} · 1 update",
        > 1 => $"{reason.Label.TrimEnd('.')} · {reason.Count} updates",
        _ => reason.Label
    }).ToList();
}

/// <summary>Local simulation. This editor cannot grant permission or save preferences.</summary>
public sealed partial class InsightQuietWorkspace : ObservableObject
{
    public InsightQuietWorkspace(InsightPreferences saved, InsightQuietReport report, int notificationCeiling = 100)
    {
        Revision = saved.Revision;
        TimeZone = InsightTimeZoneEditor.Resolve(saved.TimeZone) is { } zone
            ? $"Quiet hours use {zone.Id}."
            : "Unsupported time zone. Choose a named zone or UTC in Delivery and escalation.";
        QuietStart = InsightSettings.Parse(saved.QuietStart);
        QuietEnd = InsightSettings.Parse(saved.QuietEnd);
        Level = Array.IndexOf(InsightSettings.LevelValues, saved.Level);
        NotificationCeiling = notificationCeiling;
        DailyLimit = Math.Clamp(saved.DailyLimit, 0, NotificationCeiling);
        Toast = saved.Toast;
        Push = saved.Push;
        Voice = saved.Voice;
        Update(report);
    }

    public int Revision { get; }

    public int NotificationCeiling { get; }

    public string TimeZone { get; }

    public string[] Levels { get; } = ["Minimal", "Balanced", "Proactive", "Custom"];

    [ObservableProperty]
    public partial TimeSpan QuietStart { get; set; }

    [ObservableProperty]
    public partial TimeSpan QuietEnd { get; set; }

    [ObservableProperty]
    public partial int Level { get; set; }

    [ObservableProperty]
    public partial double DailyLimit { get; set; }

    [ObservableProperty]
    public partial bool Toast { get; set; }

    [ObservableProperty]
    public partial bool Push { get; set; }

    [ObservableProperty]
    public partial bool Voice { get; set; }

    [ObservableProperty]
    public partial string Checked { get; private set; } = "";

    [ObservableProperty]
    public partial InsightDeliverySummary Current { get; private set; } = new(0, []);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    public partial InsightDeliverySummary? Preview { get; private set; }

    public bool HasPreview => Preview != null;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Level) or nameof(DailyLimit) or nameof(QuietStart) or nameof(QuietEnd)
            or nameof(Toast) or nameof(Push) or nameof(Voice))
            Preview = null;

        base.OnPropertyChanged(e);
    }

    internal InsightQuietPreview? Draft()
    {
        if (!double.IsInteger(DailyLimit) || DailyLimit < 0 || DailyLimit > NotificationCeiling ||
            InsightSettings.LevelValues.ElementAtOrDefault(Level) is not { } level)
            return null;

        return new(InsightSettings.Format(QuietStart), InsightSettings.Format(QuietEnd),
            (int)DailyLimit, level, Toast, Push, Voice);
    }

    internal void Update(InsightQuietReport report, bool compared = false)
    {
        // Background refresh never submits a draft. Drop stale results if the baseline changes.
        if (compared || Current.Eligible != report.Eligible || !Current.Reasons.SequenceEqual(report.Reasons))
            Preview = report.Preview is { } result ? new(result.Eligible, result.Reasons) : null;

        Current = new(report.Eligible, report.Reasons);
        Checked = $"Delivery conditions at {report.AsOf.ToLocalTime():t} · Counts can overlap.";
    }
}
