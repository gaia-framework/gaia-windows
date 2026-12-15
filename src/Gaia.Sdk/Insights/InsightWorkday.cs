using System.Globalization;

namespace Gaia.Sdk.Insights;

/// <summary>One local interval starting on an ISO weekday (Monday 1 through Sunday 7).</summary>
public sealed record InsightWorkday(int Day, string Start, string End)
{
    /// <summary>Validates a weekly schedule, including overnight overlaps across the week boundary.</summary>
    public static string? ValidationError(IReadOnlyList<InsightWorkday> schedule)
    {
        if (schedule is not { Count: >= 1 and <= 7 })
            return "Choose at least one workday and at most seven.";

        var intervals = new Dictionary<int, (TimeOnly Start, TimeOnly End)>();
        foreach (var entry in schedule)
        {
            if (entry == null || entry.Day is < 1 or > 7 || intervals.ContainsKey(entry.Day))
                return "Choose one set of hours per day.";
            if (!Parse(entry.Start, out var start) || !Parse(entry.End, out var end))
                return "Use 24-hour times from 00:00 to 23:59.";
            if (start == end)
                return $"Choose different start and end times for {Name(entry.Day)}.";

            intervals.Add(entry.Day, (start, end));
        }

        foreach (var (day, interval) in intervals)
        {
            var next = day % 7 + 1;
            if (interval.End < interval.Start && intervals.TryGetValue(next, out var following) && interval.End > following.Start)
                return $"{Name(day)} overlaps {Name(next)}. Adjust the end or start time.";
        }

        return null;
    }

    private static string Name(int day) => CultureInfo.CurrentCulture.DateTimeFormat.GetDayName((DayOfWeek)(day % 7));

    private static bool Parse(string time, out TimeOnly value) =>
        TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
}
