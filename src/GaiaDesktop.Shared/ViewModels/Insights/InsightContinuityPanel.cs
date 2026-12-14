using System.Globalization;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed record InsightLearningChoice(string Label, string Help, bool Enabled, bool CanChange, InsightLearningUpdate Change);

public sealed record InsightRelatedItem(string Id, string Label, string AccessibleName);

public sealed record InsightGroupCard(InsightGroup Data, IReadOnlyList<InsightRelatedItem> Links)
{
    public string Heading => Data.Urgent ? "Urgent · " + Data.Title : Data.Title;
}

public sealed record InsightSignalCard(InsightSignal Data)
{
    public string Heading => $"{CultureInfo.CurrentCulture.TextInfo.ToTitleCase(Data.Kind.Replace('_', ' '))} · Expires {Data.ExpiresAt.ToLocalTime():g}";

    public string ForgetLabel => $"Forget feedback about {Data.Kind.Replace('_', ' ')}";
}

public sealed record InsightGoalCard(InsightGoal Data, IReadOnlyList<InsightRelatedItem> Links, string TrackingNote)
{
    public string Progress
    {
        get
        {
            if (Data.State == "completed")
                return "";

            var steps = Steps.Where(step => !step.Inactive).ToList();
            var label = TrackingNote.Length == 0 ? "" : "Manual steps · ";
            return steps.Count == 0 ? "" : $"{label}{steps.Count(step => step.Step.Done)} of {steps.Count} complete";
        }
    }

    public string State => Data.State switch { "paused" => "Paused", "completed" => "Completed", _ => "Active" };

    public string EditLabel => "Edit " + Data.Title;

    public string DeleteLabel => "Delete " + Data.Title;

    public IReadOnlyList<InsightStepRow> Steps { get; } = Data.Steps
        .Select((step, index) => new InsightStepRow(Data, step, index, TrackingNote.Length > 0)).ToList();
}

public sealed record InsightStepRow(InsightGoal Goal, InsightMilestone Step, int Index, bool TrackingStopped)
{
    public bool Automatic => InsightGoalEditor.IsTracker(Step.Label);

    public bool Inactive => Automatic && TrackingStopped;

    public bool ShowCheck => !Inactive;

    public bool CanCheck => !Automatic && Goal.State != "completed";

    public string Detail => this switch
    {
        { Inactive: true } => "Automatic check inactive",
        { Automatic: false } => Step.Detail,
        _ when string.IsNullOrWhiteSpace(Step.Detail) => "Checked automatically",
        _ => "Automatic · " + Step.Detail
    };

    public InsightGoalUpdate Toggle() => new(Goal.Title, Goal.State,
        Goal.Steps.Select((entry, index) => new InsightMilestoneUpdate(entry.Label,
            !InsightGoalEditor.IsTracker(entry.Label) && (index == Index ? !entry.Done : entry.Done))).ToList(), Goal.Id);
}

/// <summary>Immutable view of one server revision. Commands must originate from this exact view.</summary>
public sealed class InsightContinuityPanel
{
    public InsightContinuityPanel(InsightContinuity data, InsightPreferences saved, string destination)
    {
        Revision = data.Revision;
        Destination = destination;
        Groups = data.Groups.OrderByDescending(group => group.Urgent)
            .Select(group => new InsightGroupCard(group, Links(group.ItemIds, group.Title))).ToList();
        Goals = data.Goals.Select(goal => new InsightGoalCard(goal, Links(goal.Matches, goal.Title),
            TrackingNote(goal, saved, data.BackgroundInvestigations))).ToList();
        Signals = data.Signals.Select(signal => new InsightSignalCard(signal)).ToList();
        Reflections = data.Reflections.Where(text => !string.IsNullOrWhiteSpace(text)).ToList();
        CatchUpNote = Groups.Count > 0 ? "" : data.SmartCatchUp
            ? "No related updates to group right now." : "Turn on Smart catch up to see related updates together.";

        var canReview = saved.ReflectOnFeedback == true && saved.Personalize &&
            saved.Sources.Contains("identity") && saved.Sources.Contains("learned");
        Choices =
        [
            new("Smart catch up", "Group related changes and items on hold into short briefings.",
                data.SmartCatchUp, true, new(SmartCatchUp: !data.SmartCatchUp)),
            new("Remember feedback", saved.Personalize
                ? "Use past feedback to adjust similar suggestions. You can forget individual signals below."
                : "Enable personalization in Settings under Model use first.",
                data.RememberFeedback, data.RememberFeedback || saved.Personalize,
                new(RememberFeedback: !data.RememberFeedback)),
            new("Background investigations", saved.Investigate
                ? "Check permitted sources for context. These checks are read-only and cannot change external records."
                : "Allow investigation of permitted sources in Settings under Model use first.",
                data.BackgroundInvestigations, data.BackgroundInvestigations || saved.Investigate,
                new(BackgroundInvestigations: !data.BackgroundInvestigations)),
            new("Review behavior", canReview
                ? "Summarize recent patterns for your review."
                : "Requires personalization and feedback reflections in Model use, plus Adaptive Identity and Learned memory in Sources.",
                data.ReviewBehavior, data.ReviewBehavior || canReview, new(ReviewBehavior: !data.ReviewBehavior))
        ];
    }

    public int Revision { get; }

    public string Destination { get; }

    public string CatchUpNote { get; }

    public IReadOnlyList<InsightLearningChoice> Choices { get; }

    public IReadOnlyList<InsightGoalCard> Goals { get; }

    public IReadOnlyList<InsightGroupCard> Groups { get; }

    public IReadOnlyList<InsightSignalCard> Signals { get; }

    public IReadOnlyList<string> Reflections { get; }

    public bool CanCreate => Goals.Count < 12;

    public string GoalNote => Goals.Count == 0 ? "Add a goal with milestones to follow progress in this view."
        : CanCreate ? "" : "This view has 12 goals. Delete one before adding another.";

    public bool HasSignals => Signals.Count > 0;

    public string SignalNote => HasSignals ? "" : "No remembered feedback in this view.";

    public string ReflectionNote => Reflections.Count == 0 ? "No recent summaries in this view." : "";

    public bool Contains(string id) => Groups.Any(group => group.Links.Any(link => link.Id == id)) ||
        Goals.Any(goal => goal.Links.Any(link => link.Id == id));

    private static string TrackingNote(InsightGoal goal, InsightPreferences saved, bool background)
    {
        if (!goal.Steps.Any(step => InsightGoalEditor.IsTracker(step.Label)))
            return "";

        return goal.State switch
        {
            "paused" => "Automatic checks are paused. Edit the goal and choose Active to resume.",
            "completed" => "Automatic checks stopped when you completed this goal.",
            _ when !saved.Categories.Contains("dependency") => "Select Dependencies in Settings under General to allow release checks.",
            _ when !saved.Investigate => "Allow investigations in Settings under Model use to enable release checks.",
            _ when !background => "Turn on Background investigations in Account options to check releases.",
            _ => ""
        };
    }

    private static List<InsightRelatedItem> Links(IReadOnlyList<string> ids, string title) =>
        ids.Where(id => !string.IsNullOrWhiteSpace(id) && id is not ("." or "..")).Distinct()
            .Select((id, index) =>
            {
                var label = ids.Count == 1 ? "View insight" : $"View insight {index + 1}";
                return new InsightRelatedItem(id, label, $"{label} for {title}");
            }).ToList();
}
