namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed record InsightReminderChoice(string Timing, DateTimeOffset At);

public sealed record InsightReminderOption(string Timing, string Label, bool Available);

/// <summary>Resolve calendar choices in the owner's Insights zone against the server clock.</summary>
public sealed class InsightReminderSchedule
{
    private readonly TimeZoneInfo zone;
    private readonly Func<DateTimeOffset> now;
    private readonly DateTimeOffset? deadline;
    private readonly Dictionary<string, DateTimeOffset> presets = [];

    public InsightReminderSchedule(DateTimeOffset? due, TimeZoneInfo zone, Func<DateTimeOffset> now)
    {
        this.zone = zone;
        this.now = now;
        deadline = due;
        var current = now();
        var options = new List<InsightReminderOption>();
        var hour = current.AddHours(1);
        if (due is { } confirmed)
        {
            Add("deadline", "At the deadline", confirmed);
            Add("before_15m", "15 minutes before", confirmed.AddMinutes(-15));
            Add("before_1h", "1 hour before", confirmed.AddHours(-1));
            var morning = Local(confirmed).Date.AddHours(9);
            if (!zone.IsInvalidTime(morning) && !zone.IsAmbiguousTime(morning))
                Add("morning", "Deadline morning", TimeZoneInfo.ConvertTimeToUtc(morning, zone));
        }

        Add("in_1h", "In 1 hour", hour);
        options.Add(new("custom", "Choose a date and time", due == null || due > current));
        Options = options;
        InitialDate = Local(due < hour ? due.Value : hour).DateTime;
        Description = due.HasValue
            ? $"Deadline · {Local(due.Value):g} ({zone.Id}). Choose a future time up to the deadline."
            : $"No confirmed deadline. Choose a future time in {zone.Id}.";

        void Add(string timing, string label, DateTimeOffset at)
        {
            presets.Add(timing, at);
            options.Add(new(timing, $"{label} · {Local(at):g}", InRange(at, current)));
        }
    }

    public IReadOnlyList<InsightReminderOption> Options { get; }

    public DateTime InitialDate { get; }

    public string Description { get; }

    public InsightReminderChoice Choose(string timing, DateTime? date = null, TimeSpan? time = null)
    {
        var current = now();
        DateTimeOffset instant;
        if (timing == "custom")
        {
            if (!date.HasValue || !time.HasValue || time.Value < TimeSpan.Zero || time.Value >= TimeSpan.FromDays(1))
                throw new ArgumentException("Choose a date and time.");

            var local = DateTime.SpecifyKind(date.Value.Date + time.Value, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
                throw new ArgumentException("The clock changes at this time. Choose another time.");

            instant = TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }
        else if (!presets.TryGetValue(timing, out instant))
            throw new ArgumentException("Choose a reminder time.");
        else if (timing == "in_1h")
            instant = current.AddHours(1);

        if (!InRange(instant, current))
            throw new ArgumentException("Choose a future time within one year, no later than the deadline.");

        return new(timing, instant);
    }

    private DateTimeOffset Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, zone);

    private bool InRange(DateTimeOffset instant, DateTimeOffset current) =>
        instant > current && instant <= current.AddDays(365) && (deadline == null || instant <= deadline);
}
