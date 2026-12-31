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

    public string ForgetLabel => $"Forget this {Data.Kind.Replace('_', ' ')} entry · {Reason}";

    public string Reason => Data.Reason switch
    {
        "behavior_snoozed" => "You snoozed this update",
        "behavior_dismissed" => "You dismissed this update",
        "behavior_resolved_early" => "You resolved this before an alert",
        "behavior_investigated" => "You investigated within an hour",
        "prefer_push" => "You preferred a push notification",
        "prefer_voice" => "You preferred a spoken update",
        "fewer" => "Show fewer updates like this",
        "useful" => "You found this update useful",
        "accurate" => "You confirmed this update was accurate",
        "inaccurate" or "incorrect" => "You marked this update incorrect",
        "already_done" => "You had already completed this",
        "resolve" => "You marked this update resolved",
        "missed" => "You said GAIA missed something",
        "wrong_timing" or "bad_timing" => "Poor timing",
        _ => Data.Reason.Replace('_', ' ')
    };
}

public sealed record InsightGoalCard(InsightGoal Data, IReadOnlyList<InsightRelatedItem> Links, string TrackingNote)
{
    public InsightSituationCard? Situation { get; init; }

    public bool CanCompare { get; init; }

    public string ExploreLabel => "Explore a change for " + Data.Title;

    public string Title => Data.Title;

    public string Target { get; init; } = "";

    public bool HasSituation => Situation != null;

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
    public string Label => Step.Label;

    public bool Automatic => InsightGoalEditor.IsTracker(Step.Label);

    public bool Inactive => Automatic && TrackingStopped;

    public bool ShowCheck => !Inactive;

    public bool CanCheck => !Automatic && Goal.State != "completed";

    public string Estimate => Step.Minutes is { } minutes ? $"{minutes:N0} min estimated" : "";

    public string Detail => this switch
    {
        { Inactive: true } => "Automatic check inactive",
        { Automatic: false } => Step.Detail,
        _ when string.IsNullOrWhiteSpace(Step.Detail) => "Checked automatically",
        _ => "Automatic · " + Step.Detail
    };

    public InsightGoalUpdate Toggle()
    {
        var update = new InsightGoalUpdate(Goal.Title, Goal.State, Goal.Steps.Select((entry, index) =>
        {
            var step = new InsightMilestoneUpdate(entry.Label,
                !InsightGoalEditor.IsTracker(entry.Label) && (index == Index ? !entry.Done : entry.Done));
            return entry.Minutes.HasValue ? step with { Minutes = entry.Minutes } : step;
        }).ToList(), Goal.Id);

        return Goal.TargetAt.HasValue ? update with { TargetAt = Goal.TargetAt } : update;
    }
}

public sealed record InsightSuggestionCard(InsightSuggestion Data)
{
    public string Question => Data.Question ? "GAIA would like to know" : "";

    public string DismissLabel => Data.Question ? "No thanks" : "Dismiss";

    public bool ReviewChannels => Data.Effect == "channels";

    public bool CanApply => Data.Effect is null or "briefing";

    public string Label => Data.Effect switch
    {
        "channels" => "Review delivery settings",
        _ when Data.Question && !Data.Undo => "Yes, apply",
        "briefing" => Data.Undo ? "Restore normal timing" : "Hold for briefing",
        _ => Data.Undo ? "Restore ranking" : "Apply"
    };

    public bool CanDismiss => !Data.Undo;

    public string Confirmation => Data.Effect switch
    {
        "briefing" => Data.Undo ? "Normal timing restored for this view." : "Routine updates will wait for your briefing.",
        _ => Data.Undo ? "Ranking restored." : "Suggestion applied."
    };
}

/// <summary>Immutable view of one server revision. Commands must originate from this exact view.</summary>
public sealed class InsightContinuityPanel
{
    private readonly int preferencesRevision;
    private bool awaitingPreferencesRefresh;

    public InsightContinuityPanel(InsightContinuity data, InsightPreferences saved, string destination,
        bool voiceAvailable = true)
    {
        Revision = data.Revision;
        preferencesRevision = saved.Revision;
        Destination = destination;
        if (data.SpokenBriefings.HasValue)
            Briefings = new(data, saved, voiceAvailable);

        if (data.ContextualPlanning == true)
            Planning = new();

        if (Planning != null || data.SpokenBriefings.HasValue || data.WorkSchedule != null)
            PlanningZone = InsightTimeZoneEditor.Resolve(data.TimeZone ?? saved.TimeZone);

        if (data.WorkSchedule != null && (PlanningZone != null || data.TimeZone != null) &&
            InsightWorkday.ValidationError(data.WorkSchedule) == null)
        {
            EditableZone = data.TimeZone;
            WorkSchedule = data.WorkSchedule;
            WorkHours = InsightWorkHoursEditor.Summary(data.WorkSchedule);
        }

        if (saved.Personalize && saved.Reliability?.LearnOutcomes == true && data.Evaluation != null)
            Evaluation = new(data.Evaluation);

        Budget = data.InvestigationLimit is >= 0 and <= 12 ? new(data.InvestigationLimit.Value) : null;
        Situations = data.Situations?.Where(item => Guid.TryParseExact(item.Id, "D", out _))
            .OrderByDescending(item => item.UpdatedAt).Select(item => new InsightSituationCard(item, PlanningZone)).ToList() ?? [];
        Groups = data.Groups.OrderByDescending(group => group.Urgent)
            .Select(group => new InsightGroupCard(group, Links(group.ItemIds, group.Title))).ToList();
        Goals = data.Goals.Select(goal => GoalCard(goal, saved, data.BackgroundInvestigations)).ToList();
        Signals = data.Signals.Select(signal => new InsightSignalCard(signal)).ToList();
        Suggestions = SuggestionCards(data, saved.Reliability);
        Reflections = data.Reflections.Where(text => !string.IsNullOrWhiteSpace(text)).ToList();
        CatchUpNote = EmptyCatchUpNote(data.SmartCatchUp);
        Choices = LearningChoices(data, saved);
    }

    private static List<InsightSuggestionCard> SuggestionCards(InsightContinuity data, InsightReliability? policy)
    {
        if (policy == null)
            return [];

        return data.Suggestions.Where(option => option.Effect switch
        {
            null => policy.LearnOutcomes,
            "channels" or "briefing" => policy.LearnOutcomes || policy.LearnBehavior == true,
            _ => false
        }).Select(suggestion => new InsightSuggestionCard(suggestion)).ToList();
    }

    private string EmptyCatchUpNote(bool smartCatchUp)
    {
        if (Groups.Count > 0 || HasSituations)
            return "";

        return smartCatchUp
            ? "No related updates to group right now."
            : "Turn on Smart catch up to see related updates together.";
    }

    private static IReadOnlyList<InsightLearningChoice> LearningChoices(InsightContinuity data, InsightPreferences saved)
    {
        var canReview = saved.ReflectOnFeedback == true && saved.Personalize &&
            saved.Sources.Contains("identity") && saved.Sources.Contains("learned");
        return
        [
            new("Smart catch up", "Group related changes and items on hold into short briefings.",
                data.SmartCatchUp, true, new(SmartCatchUp: !data.SmartCatchUp)),
            new("Remember feedback", saved.Personalize
                ? "Use past feedback to adjust similar suggestions. Manage individual entries under Feedback and activity."
                : "Enable personalization in Settings under Learning and reflections first.",
                data.RememberFeedback, data.RememberFeedback || saved.Personalize,
                new(RememberFeedback: !data.RememberFeedback)),
            new("Background investigations", saved.Investigate
                ? "Check permitted sources for context. These checks are read-only and cannot change external records."
                : "Allow investigation of permitted sources under Background activity first.",
                data.BackgroundInvestigations, data.BackgroundInvestigations || saved.Investigate,
                new(BackgroundInvestigations: !data.BackgroundInvestigations)),
            new("Review behavior", canReview
                ? "Summarize recent patterns for your review."
                : "Enable personalization and feedback reflections under Learning and reflections, plus Adaptive Identity and Learned memory under Connected sources.",
                data.ReviewBehavior, data.ReviewBehavior || canReview, new(ReviewBehavior: !data.ReviewBehavior))
        ];
    }

    public InsightPlanning? Planning { get; }

    public bool CanPlan => Planning != null;

    public int Revision { get; }

    public string Destination { get; }

    public TimeZoneInfo? PlanningZone { get; }

    public IReadOnlyList<InsightWorkday>? WorkSchedule { get; }

    public string? EditableZone { get; }

    public string ZoneLabel => PlanningZone?.Id ?? "Unsupported time zone. Edit hours to choose a new one.";

    public bool HasWorkHours => WorkSchedule != null;

    public string WorkHours { get; } = "";

    public InsightBriefingOptions? Briefings { get; }

    public bool HasBriefings => Briefings != null;

    public InsightEvaluationCard? Evaluation { get; }

    public bool HasEvaluation => Evaluation != null;

    public InsightInvestigationBudget? Budget { get; }

    public bool HasBudget => Budget != null;

    public IReadOnlyList<InsightSituationCard> Situations { get; }

    public bool HasSituations => Situations.Count > 0;

    public string Heading => HasSituations ? "Goals and situations" : "Goals";

    public bool ShowGroups => Groups.Count > 0 || !HasSituations;

    public string CatchUpNote { get; }

    public IReadOnlyList<InsightLearningChoice> Choices { get; }

    public IReadOnlyList<InsightGoalCard> Goals { get; }

    public IReadOnlyList<InsightGroupCard> Groups { get; }

    public IReadOnlyList<InsightSignalCard> Signals { get; }

    public IReadOnlyList<InsightSuggestionCard> Suggestions { get; }

    public bool HasSuggestions => Suggestions.Count > 0;

    public IReadOnlyList<string> Reflections { get; }

    public bool CanCreate => Goals.Count < 12;

    public string GoalNote
    {
        get
        {
            if (Goals.Count == 0)
                return "Add a goal with milestones to follow progress in this view.";

            if (CanCreate)
                return "";

            return "This view has 12 goals. Delete one before adding another.";
        }
    }

    public bool HasSignals => Signals.Count > 0;

    public string SignalNote => HasSignals ? "" : "No feedback or activity saved for this view.";

    public string ReflectionNote => Reflections.Count == 0 ? "No recent summaries in this view." : "";

    public bool HasSituationItem(string id) => Situations.Any(situation => situation.Contains(id));

    public bool Contains(string id) => HasSituationItem(id) ||
        Groups.Any(group => group.Links.Any(link => link.Id == id)) ||
        Goals.Any(goal => goal.Links.Any(link => link.Id == id));

    internal void RecordLocalWrite(InsightContinuityPanel previous)
    {
        // Each successful save advances the shared account revision once. A jump may include
        // another writer's changes, so only follow consecutive saves from a synchronized panel.
        awaitingPreferencesRefresh = Revision == previous.Revision + 1 &&
            (previous.preferencesRevision == previous.Revision || previous.awaitingPreferencesRefresh);
    }

    private bool MatchesPreferences(InsightContinuityPanel previous) =>
        preferencesRevision == previous.preferencesRevision ||
        (previous.awaitingPreferencesRefresh && preferencesRevision == Revision);

    internal void RestorePreview(InsightContinuityPanel? previous)
    {
        if (Planning == null || previous?.Planning is not { HasResult: true } preview)
            return;

        // Milestones and authorized evidence can change without a new continuity revision.
        // Keep the original as-of result, but bind its commands to the refreshed cards.
        if (Revision != previous.Revision || !MatchesPreferences(previous) ||
            PlanningZone?.Id != previous.PlanningZone?.Id || !(WorkSchedule ?? []).SequenceEqual(previous.WorkSchedule ?? []))
            return;

        if (Goals.Count != previous.Goals.Count || !Goals.Zip(previous.Goals, SameGoal).All(same => same) ||
            !Evidence().SequenceEqual(previous.Evidence()) || !GroupItems().SequenceEqual(previous.GroupItems()))
            return;

        Planning.Next = preview.Next?.ForPanel(this);
        Planning.Comparison = preview.Comparison?.ForPanel(this);
    }

    private static bool SameGoal(InsightGoalCard current, InsightGoalCard previous) =>
        current.Data.Id == previous.Data.Id && current.Data.Title == previous.Data.Title &&
        current.Data.State == previous.Data.State && current.Data.TargetAt == previous.Data.TargetAt &&
        current.Data.Steps.SequenceEqual(previous.Data.Steps) && current.Data.Matches.SequenceEqual(previous.Data.Matches) &&
        current.TrackingNote == previous.TrackingNote;

    private IEnumerable<(string, InsightSituationLink)> Evidence() =>
        Situations.SelectMany(situation => situation.Data.Links.Select(link => (situation.Data.Id, link)));

    private IEnumerable<string> GroupItems() => Groups.SelectMany(group => group.Data.ItemIds);

    private InsightGoalCard GoalCard(InsightGoal goal, InsightPreferences saved, bool background)
    {
        // Keep the goal's own update. Other records are already labeled by relationship in the situation.
        var situation = Situations.FirstOrDefault(card => card.Data.Id == goal.Id);
        var links = Links(goal.Matches.Where(id => situation?.Contains(id) != true).ToList(), goal.Title);
        var target = goal.TargetAt is { } date && PlanningZone != null && situation?.Outlook == null
            ? $"Target · {TimeZoneInfo.ConvertTime(date, PlanningZone):g} ({PlanningZone.Id})" : "";
        return new InsightGoalCard(goal, links, TrackingNote(goal, saved, background))
        {
            Situation = situation,
            Target = target,
            CanCompare = CanPlan && goal.State == "active" && goal.Steps.Any(step => !step.Done)
        };
    }

    private static string TrackingNote(InsightGoal goal, InsightPreferences saved, bool background)
    {
        if (!goal.Steps.Any(step => InsightGoalEditor.IsTracker(step.Label)))
            return "";

        return goal.State switch
        {
            "paused" => "Automatic checks are paused. Edit the goal and choose Active to resume.",
            "completed" => "Automatic checks stopped when you completed this goal.",
            _ when !saved.Categories.Contains("dependency") => "Select Dependencies in Settings under General to allow release checks.",
            _ when !saved.Investigate => "Allow investigations in Settings under Background activity to enable release checks.",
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
