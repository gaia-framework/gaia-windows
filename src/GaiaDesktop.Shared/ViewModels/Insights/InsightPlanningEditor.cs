using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed record InsightPlanningOption(string Label, string Value);

/// <summary>Validate wall-clock input in the displayed planning zone. GAIA evaluates the resulting instant.</summary>
public sealed class InsightPlanningEditor
{
    private readonly TimeZoneInfo zone;
    private readonly InsightGoalCard? goal;

    public InsightPlanningEditor(InsightContinuityPanel panel, InsightGoalCard? goal, DateTimeOffset now)
    {
        this.goal = goal;
        zone = panel.PlanningZone ?? TimeZoneInfo.Utc;
        var start = TimeZoneInfo.ConvertTime(now.AddMinutes(30), zone);
        var end = TimeZoneInfo.ConvertTime(now.AddMinutes(90), zone);
        StartDate = new(start.Date);
        StartTime = new(start.Hour, start.Minute, 0);
        EndDate = new(end.Date);
        EndTime = new(end.Hour, end.Minute, 0);
        if (goal == null)
        {
            FocusOptions = [new("Any available work", ""), .. panel.Goals.Where(item => item.CanCompare)
                .Select(item => new InsightPlanningOption(item.Title, item.Data.Id))];
            Options = [new("Available minutes", "minutes"), new("Available until", "until"), new("Use my schedule", "schedule")];
            return;
        }

        Steps = goal.Steps.Where(item => !item.Step.Done).ToArray();
        Others = panel.Goals.Where(item => item.CanCompare && item != goal).ToArray();
        List<InsightPlanningOption> options =
        [
            new("Move the target date", "target"),
            new("Start later", "delay_start"),
            new("Block time for a meeting or time off", "busy")
        ];
        if (Steps.Any(step => step.Automatic) && Steps.Any(step => !step.Automatic))
            options.Add(new("Change when a dependency is ready", "dependency"));
        if (Steps.Count > 0)
            options.Add(new("Change a milestone estimate", "effort"));
        if (Others.Count > 0)
            options.Add(new("Prioritize this goal", "prioritize"));

        Options = options;
    }

    public string Description => goal == null ? $"Times in {zone.Id}" : $"{goal.Data.Title} · {zone.Id} · Preview only. Nothing will be saved.";

    public IReadOnlyList<InsightPlanningOption> Options { get; }

    public IReadOnlyList<InsightPlanningOption> FocusOptions { get; } = [];

    public IReadOnlyList<InsightGoalCard> Others { get; } = [];

    public IReadOnlyList<InsightStepRow> Steps { get; } = [];

    public DateTimeOffset? StartDate { get; set; }

    public TimeSpan StartTime { get; set; }

    public DateTimeOffset? EndDate { get; set; }

    public TimeSpan EndTime { get; set; }

    public InsightScenario? Scenario { get; private set; }

    public int? Minutes { get; private set; }

    public DateTimeOffset? Until { get; private set; }

    public string Validate(string? mode, double minutes, InsightStepRow? step, InsightGoalCard? other, DateTimeOffset now)
    {
        Scenario = null;
        Minutes = null;
        Until = null;
        if (!Options.Any(item => item.Value == mode))
            return "Choose an option.";

        if (mode is "effort" or "minutes")
            return ValidateMinutes(mode, minutes, step);

        if (mode == "schedule")
            return "";

        if (mode == "prioritize")
        {
            if (other == null || !Others.Contains(other))
                return "Choose the other goal.";

            Scenario = new InsightScenario.Prioritize(other.Data.Id);
            return "";
        }

        return ValidateWindow(mode, now);
    }

    private string ValidateMinutes(string mode, double minutes, InsightStepRow? step)
    {
        if (minutes is not (>= 1 and <= 1440) || !double.IsInteger(minutes))
            return "Choose a whole number of minutes from 1 to 1,440.";

        if (mode == "minutes")
            Minutes = (int)minutes;
        else if (step != null && Steps.Contains(step))
            Scenario = new InsightScenario.Effort(step.Index + 1, (int)minutes);
        else
            return "Choose the milestone to change.";

        return "";
    }

    private string ValidateWindow(string? mode, DateTimeOffset now)
    {
        if (Instant(StartDate, StartTime) is not { } start || start <= now)
            return "Choose a future time that isn’t skipped or repeated when clocks change.";

        if (mode != "until" && start - now > TimeSpan.FromDays(42))
            return "Choose a time within the next six weeks.";

        switch (mode)
        {
            case "until":
                if (start - now > TimeSpan.FromDays(1))
                    return "Choose an end time within the next 24 hours.";

                Until = start;
                break;
            case "target":
                Scenario = new InsightScenario.Target(start);
                break;
            case "delay_start":
                Scenario = new InsightScenario.DelayStart(start);
                break;
            case "dependency":
                Scenario = new InsightScenario.Dependency(start);
                break;
            case "busy":
                if (Instant(EndDate, EndTime) is not { } end || end <= start)
                    return "Choose a later end time that isn’t skipped or repeated when clocks change.";

                if (end - now > TimeSpan.FromDays(42))
                    return "Choose an end time within the next six weeks.";

                Scenario = new InsightScenario.Busy(start, end);
                break;
        }

        return "";
    }

    private DateTimeOffset? Instant(DateTimeOffset? date, TimeSpan time)
    {
        if (!date.HasValue)
            return null;

        var local = date.Value.Date.Add(time);
        return zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local) ? null : TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
