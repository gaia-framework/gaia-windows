using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightGoalEditor : ObservableObject
{
    private const string Repo = @"[a-zA-Z0-9_.-]+/[a-zA-Z0-9_.-]+";
    private const string Package = @"(?:@[a-z0-9._-]+/)?[a-z0-9._-]+@\d+\.\d+\.\d+(?:-[a-zA-Z0-9.-]+)?";

    private static readonly Regex Tracker = new(
        @"^(?:pr " + Repo + @"#[1-9]\d*|release " + Repo + " [a-zA-Z0-9_.-]+|npm " + Package +
        "|consumer " + Repo + " " + Package + ")$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly string? id;
    private readonly DateTimeOffset? originalTarget;
    private readonly TimeZoneInfo? zone;

    public InsightGoalEditor(InsightGoal? goal = null, TimeZoneInfo? planningZone = null)
    {
        zone = planningZone;
        originalTarget = goal?.TargetAt;
        if (zone != null && originalTarget.HasValue)
        {
            var local = TimeZoneInfo.ConvertTime(originalTarget.Value, zone);
            TargetDate = new DateTimeOffset(local.Date);
            TargetTime = new TimeSpan(local.Hour, local.Minute, 0);
        }

        id = goal?.Id;
        Title = goal?.Title ?? "";
        State = goal?.State switch { "paused" => 1, "completed" => 2, _ => 0 };
        if (goal == null)
            AddStep();
        else
            foreach (var step in goal.Steps)
                Steps.Add(new(step, CanPlan));

        Steps.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CanAdd));
            OnPropertyChanged(nameof(CanRemove));
        };
    }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial int State { get; set; }

    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    public ObservableCollection<InsightStepEditor> Steps { get; } = [];

    public bool CanPlan => zone != null;

    public string TargetTimeLabel => $"Target time · {zone?.Id}";

    public string TargetHelp => $"Dates use {zone?.Id}. Leave the date blank to use a confirmed deadline linked to this goal.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTarget))]
    public partial DateTimeOffset? TargetDate { get; set; }

    public bool HasTarget => TargetDate.HasValue;

    public TimeSpan TargetTime { get; set; } = TimeSpan.FromHours(17);

    public void AddStep() => Steps.Add(new(null, CanPlan));

    public bool CanAdd => Steps.Count < 10;

    public bool CanRemove => Steps.Count > 1;

    public static bool IsTracker(string label)
    {
        var value = label.Trim();
        return value.StartsWith("pr ", StringComparison.Ordinal) || value.StartsWith("release ", StringComparison.Ordinal) ||
            value.StartsWith("npm ", StringComparison.Ordinal) || value.StartsWith("consumer ", StringComparison.Ordinal);
    }

    public InsightGoalUpdate? Build()
    {
        var state = State switch { 0 => "active", 1 => "paused", 2 => "completed", _ => "" };
        Error = "";
        if (Title.Trim().Length is < 1 or > 100)
            Error = "Enter a title of up to 100 characters.";
        else if (state.Length == 0)
            Error = "Select a goal status.";
        else if (Steps.Count is < 1 or > 10 || Steps.Any(step => step.Label.Trim().Length is < 1 or > 180))
            Error = "Add 1 to 10 milestones. Each needs a label of up to 180 characters.";
        else if (Steps.Any(step => IsTracker(step.Label) && !Tracker.IsMatch(step.Label.Trim())))
            Error = "Check the format of the automatic milestones against the examples.";
        else if (Steps.Any(step => !step.ValidMinutes))
            Error = "Enter a whole number of minutes from 1 to 4,800 or leave the estimate blank.";

        if (Error.Length > 0)
            return null;

        var update = new InsightGoalUpdate(Title.Trim(), state, Steps.Select(step => step.Build()).ToList(), id);

        return ApplyTarget(update);
    }

    private InsightGoalUpdate? ApplyTarget(InsightGoalUpdate update)
    {
        if (zone == null)
            return update;

        if (TargetDate == null)
            return originalTarget == null ? update : update with { TargetAt = null };

        return WithLocalTarget(update, TargetDate.Value.Date.Add(TargetTime), zone);
    }

    private InsightGoalUpdate? WithLocalTarget(InsightGoalUpdate update, DateTime local, TimeZoneInfo timeZone)
    {
        if (originalTarget.HasValue)
        {
            var previous = TimeZoneInfo.ConvertTime(originalTarget.Value, timeZone);
            if (previous.Date == local.Date && previous.Hour == local.Hour && previous.Minute == local.Minute)
                return update with { TargetAt = originalTarget };
        }

        if (timeZone.IsInvalidTime(local) || timeZone.IsAmbiguousTime(local))
        {
            Error = "Choose a different time. This one is skipped or repeated when the clocks change.";
            return null;
        }

        return update with { TargetAt = TimeZoneInfo.ConvertTimeToUtc(local, timeZone) };
    }
}

public sealed partial class InsightStepEditor(InsightMilestone? original = null, bool canPlan = false) : ObservableObject
{
    public bool CanPlan { get; } = canPlan;

    [ObservableProperty]
    public partial string Estimate { get; set; } = original?.Minutes?.ToString() ?? "";

    public bool ValidMinutes => string.IsNullOrWhiteSpace(Estimate) || int.TryParse(Estimate, out var value) && value is >= 1 and <= 4800;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    public partial string Label { get; set; } = original?.Label ?? "";

    public string Hint
    {
        get
        {
            if (Label.Trim().StartsWith("npm ", StringComparison.Ordinal))
                return "Automatic check · Sends this package name and version to the public npm registry.";

            if (InsightGoalEditor.IsTracker(Label))
                return "Automatic check · Requires the selected GitHub repository.";

            if (original?.Done == true && Label.Trim() != original.Label)
                return "Changing this milestone resets its progress.";

            return "";
        }
    }

    public InsightMilestoneUpdate Build()
    {
        var step = new InsightMilestoneUpdate(Label.Trim(),
            !InsightGoalEditor.IsTracker(Label) && original?.Label == Label.Trim() && original.Done);
        if (int.TryParse(Estimate, out var minutes))
            return step with { Minutes = minutes };

        return original?.Minutes == null ? step : step with { Minutes = null };
    }
}
