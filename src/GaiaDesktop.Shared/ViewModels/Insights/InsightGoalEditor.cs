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

    public InsightGoalEditor(InsightGoal? goal = null)
    {
        id = goal?.Id;
        Title = goal?.Title ?? "";
        State = goal?.State switch { "paused" => 1, "completed" => 2, _ => 0 };
        if (goal == null)
            Steps.Add(new());
        else
            foreach (var step in goal.Steps)
                Steps.Add(new(step));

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

        return Error.Length > 0 ? null : new(Title.Trim(), state, Steps.Select(step => step.Build()).ToList(), id);
    }
}

public sealed partial class InsightStepEditor(InsightMilestone? original = null) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    public partial string Label { get; set; } = original?.Label ?? "";

    public string Hint => Label.Trim().StartsWith("npm ", StringComparison.Ordinal)
        ? "Automatic check · Sends this package name and version to the public npm registry."
        : InsightGoalEditor.IsTracker(Label) ? "Automatic check · Requires the selected GitHub repository."
        : original?.Done == true && Label.Trim() != original.Label ? "Changing this milestone resets its progress." : "";

    public InsightMilestoneUpdate Build() => new(Label.Trim(),
        !InsightGoalEditor.IsTracker(Label) && original?.Label == Label.Trim() && original.Done);
}
