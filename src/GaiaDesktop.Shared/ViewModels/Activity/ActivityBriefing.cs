using System.Globalization;
using Gaia.Sdk.Activity;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed record AssignmentSettings(int Revision, string Alerts, bool Learning, ActivityScope Scope)
{
    public static AssignmentSettings From(ActivityContinuity state, ActivityScope scope) =>
        new(state.Revision, state.Alerts, state.Learning, scope);

    public static IReadOnlyList<string> Modes { get; } = ["inbox", "important", "all"];

    public bool CanAlert => Scope.AssistantId == null;

    public string DisplayMode => CanAlert ? Alerts : "inbox";

    public string DeliveryHelp => Scope switch
    {
        { AssistantId: not null } => "Assistant assignments stay in your inbox. Push notifications and voice offers are unavailable here.",
        { ProjectId: not null } => "In Insights, enable push notifications, select this project as a source and allow it under Important alerts → Project alerts. Voice offers are limited to personal calls.",
        _ => "Enable push notifications in Insights for device alerts. GAIA can offer updates during eligible personal calls when Voice offers and Spoken briefings are both on."
    };

    public string Summary => DisplayMode switch
    {
        "inbox" => "Inbox only",
        "important" => "Important alerts",
        "all" => "Important alerts and completions",
        _ => "Check assignment settings"
    } + (Learning ? "  ·  Learning on" : "  ·  Learning off");
}

public sealed class ActivityBriefing(ActivityDestination destination, ActivityContinuity state, bool enabled)
{
    public ActivityDestination Destination => destination;

    public ActivityContinuity State => state;

    public AssignmentSettings Settings { get; } = AssignmentSettings.From(state, destination.Scope);

    public bool CanPlan => enabled;

    public bool CanConfigure => state.Planning != null;

    public bool CanReviewAdvice => state.ContextualAdvice == true && state.Learning;

    public IReadOnlyList<ActivityRecommendation> Recommendations =>
        CanConfigure && CanPlan ? state.Recommendations ?? [] : [];

    public bool HasRecommendations => Recommendations.Count > 0;

    public string Reliability => CanConfigure && state.Reliability is { } report
        ? $"Recent outcomes · {report.Verified} verified · {report.Confirmed} owner-confirmed · {report.Uncertain} uncertain" +
            $" · {report.Failed} failed · {report.Corrected} corrected · {report.Reversed} changed"
        : "";

    public bool CanMark => state.Partial.Count == 0;

    public string ReviewNote =>
        $"Mark {(state.Total > 3 ? $"all {state.Total} updates" : "updates")} through {state.AsOf.LocalDateTime:g} reviewed across devices. Pending decisions stay visible.";

    public string ScopeLabel => state.Since is { } since
        ? $"{destination.Label}  ·  Since {since.LocalDateTime:g}"
        : $"{destination.Label}  ·  First check";

    public string Summary => state.Total switch
    {
        0 when CanMark => "You’re caught up.",
        0 => "No updates from the sources checked.",
        1 => "1 update",
        _ when state.Total > 3 => $"Top 3 of {state.Total} updates",
        _ => $"{state.Total} updates"
    };

    public string Partial
    {
        get
        {
            if (CanMark)
                return "";

            return $"Briefing incomplete. Couldn’t check {string.Join(", ", state.Partial.Select(SourceName))}. " +
                (state.Partial.Contains("insight")
                    ? "Review Connected sources in Insights settings. Learned memory requires Memory learning to be on. "
                    : "") +
                "Refresh before marking reviewed.";
        }
    }

    private static string SourceName(string source) => source == "insight" ? "Insights" : source;

    public IReadOnlyList<BriefingRow> Rows { get; } = state.Items.Take(3)
        .Select(item => new BriefingRow(new ActivityRow(item with
        {
            ProjectId = destination.ProjectId, AssistantId = destination.AssistantId
        }, destination.Label), item.Reason)).ToList();

    public IReadOnlyList<ObjectiveRow> Objectives { get; } = state.Goals.Select(goal => new ObjectiveRow(goal, enabled)
    {
        LinkedGoal = state.LinkableGoals?.FirstOrDefault(link => link.Id == goal.InsightGoalId)?.Title
    }).ToList();

    public string ObjectivesTitle => $"Objectives ({state.Goals.Count})";

    public bool EmptyObjectives => state.Goals.Count == 0;

    public IReadOnlyList<RoutineRow> Routines { get; } = state.Routines.Select(routine => new RoutineRow(routine, enabled && routine.Enabled != false)
    {
        CanEdit = state.Planning != null && routine.Version is > 0
    }).ToList();

    public string RoutinesTitle => $"Saved routines ({state.Routines.Count})";

    public bool EmptyRoutines => state.Routines.Count == 0;

    public string LessonsTitle => $"Outcomes ({state.Lessons.Count})  ·  Suggestions ({state.Suggestions.Count})";

    public string LearningNote
    {
        get
        {
            if (!state.Learning)
                return "Turn on learning in Alerts & learning to get suggestions from future outcomes here.";

            if (state.Lessons.Count == 0 && state.Suggestions.Count == 0)
                return "New outcomes will appear here.";

            return "Review what GAIA learned. Forget individual outcomes or turn off learning to clear them all.";
        }
    }

    public bool HasPlan => state.Plan != null;

    public string PlanTitle => $"Draft  ·  {state.Plan?.Title}";

    public ActivityPlanEditor? Editor { get; internal set; } = state.Plan is { } plan ? new(plan) : null;
}

public sealed record BriefingRow(ActivityRow Row, string Reason)
{
    public string Caption => $"{Row.Source}  ·  {Row.State}  ·  {Row.Item.UpdatedAt.LocalDateTime:g}";

    public bool CanOpen => Row.Item.Source == "delegation" || Row.HasSource;

    public string OpenLabel => Row.Item.Source == "delegation" ? "Open assignment" : "Open source";

    public string OpenName => $"{OpenLabel} · {Row.Item.Title}";
}

public sealed record ObjectiveRow(ActivityObjective Goal, bool Enabled)
{
    public string? LinkedGoal { get; init; }

    public string Link
    {
        get
        {
            if (Goal.InsightGoalId == null)
                return "";

            if (LinkedGoal == null)
                return "Linked Insights goal · review its availability";

            return $"Insights goal · {LinkedGoal}";
        }
    }

    public string Progress => $"{ActivityRow.Label(Goal.Status)}  ·  {Goal.Completed} of {Goal.Milestones.Count} " +
        (Goal.Milestones.Count == 1 ? "milestone" : "milestones") +
        (Goal.TargetAt is { } target ? $"  ·  Target {target.LocalDateTime:g}" : "");

    public string Next => Goal.Next is { Length: > 0 } next ? $"Next · {next}" : "";

    public bool Active => Goal.Status == "active";

    public bool CanAdvance => Active && Goal.Completed < Goal.Milestones.Count;

    public bool CanPlan => Enabled && CanAdvance;

    public bool Paused => Goal.Status == "paused";

    public string Milestones => string.Join(Environment.NewLine, Goal.Milestones.Select((line, index) =>
        $"{index + 1}. {(index < Goal.Completed ? "Done · " : "")}{line}"));

    public IEnumerable<LinkedAssignment> Assignments => Goal.AssignmentIds.Select((id, index) => new LinkedAssignment(id, index + 1));
}

public sealed record LinkedAssignment(string Id, int Number)
{
    public string Label => $"Open assignment {Number}";
}

public sealed record RoutineRow(ActivityRoutine Routine, bool CanPlan)
{
    public static string InputError(ActivityRoutineParameter field, string value)
    {
        if (value.Length > 160)
            return "Use 160 characters or fewer.";

        if (value.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
            return "Use one line without tabs or control characters.";

        if (field.Kind == "date" && !string.IsNullOrWhiteSpace(value) && !IsTimestamp(value.Trim()))
            return "Enter a valid date and time with seconds and Z or a UTC offset, such as 2027-03-21T10:00:00Z.";

        return "";
    }

    // Validate without converting the instant. Preserve the caller's offset and fractional precision.
    private static bool IsTimestamp(ReadOnlySpan<char> text)
    {
        const int seconds = 19;
        if (text.Length <= seconds || !DateTime.TryParseExact(text[..seconds], "yyyy-MM-dd'T'HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return false;

        if (text[^1] == 'Z')
            text = text[..^1];
        else if (text[^6] is '+' or '-' && TimeOnly.TryParseExact(text[^5..], "HH:mm",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            text = text[..^6];
        else
            return false;

        return text.Length == seconds || text.Length > seconds + 1 && text[seconds] == '.' &&
            !text[(seconds + 1)..].ContainsAnyExceptInRange('0', '9');
    }

    public bool CanEdit { get; init; }

    public bool CanRestore => CanEdit && Routine.History?.Any(entry => entry.Version != Routine.Version) == true;

    public IReadOnlyList<RoutineExecutionRow> Recent { get; } = (Routine.Executions ?? [])
        .OrderByDescending(row => row.UpdatedAt)
        .Take(5)
        .Select(row => new RoutineExecutionRow(row))
        .ToList();

    public bool HasRecent => Recent.Count > 0;

    public string Uses => (Routine.Enabled == false ? "Off  ·  " : "") +
        (Routine.Version is int version ? $"Version {version}  ·  " : "") +
        (Routine.Uses switch
        {
            0 => "Not used yet",
            1 => "Used once",
            _ => $"Used {Routine.Uses} times"
        });

    public string Steps => string.Join(Environment.NewLine, Routine.Steps.Select((step, index) => $"{index + 1}. {step}"));

    public bool LongPreview => Routine.Steps.Count > 3 || Steps.Length > 180;

    public string ShortPreview => LongPreview ? "" : Steps;

    public string StepsTitle => $"Routine steps ({Routine.Steps.Count})";
}

public sealed record RoutineExecutionRow(ActivityRoutineExecution Execution)
{
    public string Caption => $"Version {Execution.Version}  ·  {ActivityRow.Label(Execution.Status)}  ·  {Execution.UpdatedAt.LocalDateTime:g}";

    public string OpenName => $"Open assignment · {Execution.Title} · {Caption}";
}

public sealed record RoutineRevisionRow(ActivityRoutineVersion Entry)
{
    public string Caption => $"Version {Entry.Version} · {Entry.Title}" + (Entry.Enabled switch
    {
        true => " · On",
        false => " · Off",
        null => ""
    });

    public IReadOnlyList<ActivityRoutineParameter> Defaults { get; } =
        (Entry.Parameters ?? []).Where(field => !string.IsNullOrWhiteSpace(field.Value)).ToList();

    public string DefaultsLabel
    {
        get
        {
            if (Defaults.Count == 0)
            {
                if (Entry.Parameters == null)
                    return "Defaults unavailable for this version";

                return "No saved defaults";
            }

            return $"Saved defaults ({Defaults.Count})";
        }
    }
}

/// <summary>Retain unsent edits while the same plan remains current in the same destination.</summary>
public sealed class ActivityPlanEditor(ActivityPlan plan)
{
    public string Title { get; set; } = plan.Title;

    public string Steps { get; set; } = string.Join(Environment.NewLine, plan.Steps);

    public IReadOnlyList<string> Evidence { get; } = plan.Preserved.Select(FormatEvidence).ToList();

    // A newer briefing may preserve local edits only while the reviewed source
    // and authority are unchanged. A matching ID alone does not establish that.
    internal bool Matches(ActivityPlan current) =>
        current.Id == plan.Id && current.Revision == plan.Revision && current.SourceId == plan.SourceId &&
        current.GoalId == plan.GoalId && current.Permission == plan.Permission && current.ChangeLimit == plan.ChangeLimit &&
        current.Title == plan.Title && current.Steps.SequenceEqual(plan.Steps) &&
        current.Preserved.SequenceEqual(plan.Preserved) && current.Removed.SequenceEqual(plan.Removed);

    private static string FormatEvidence(string entry)
    {
        const string separator = " · ";
        var index = entry.LastIndexOf(separator, StringComparison.Ordinal);
        if (index < 0 || !DateTimeOffset.TryParseExact(entry.AsSpan(index + separator.Length),
            "yyyy-MM-dd'T'HH:mm:ss.FFF'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time))
            return entry;

        return $"{entry[..index]}{separator}{time.LocalDateTime:g}";
    }

    public static string[] Lines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static string ValidateLines(string text, int max, bool optional = false)
    {
        var lines = Lines(text);
        if (lines.Length > max || !optional && lines.Length == 0)
            return $"Enter {(optional ? "up to" : "1 to")} {max} lines.";

        return lines.Any(line => line.Length > 300 || line.Any(char.IsControl))
            ? "Use up to 300 characters on each line without tabs." : "";
    }

    public string Validate(int maxSteps)
    {
        if (string.IsNullOrWhiteSpace(Title) || Title.Trim().Length > 200)
            return "Use a title of 1 to 200 characters.";

        var error = ValidateLines(Steps, Math.Min(16, maxSteps));
        if (error.Length != 0)
            return error;

        var lines = Lines(Steps);
        if (lines.Distinct(StringComparer.Ordinal).Count() != lines.Length)
            return "Give each step a distinct description.";

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (!line.StartsWith("after ", StringComparison.OrdinalIgnoreCase) ||
                !char.IsAsciiDigit(line[6]) && !line.StartsWith("after none:", StringComparison.OrdinalIgnoreCase))
                continue;

            var separator = line.IndexOf(": ", StringComparison.Ordinal);
            if (separator <= 6 || separator + 2 >= line.Length || !line.StartsWith("after ", StringComparison.Ordinal))
                return $"Start step {i + 1} with “after 1: ” or “after none: ” to specify dependencies.";

            if (!ValidDependencies(line[6..separator], i))
                return $"Step {i + 1} must reference earlier steps only once. Use “after none: ” for an independent check.";
        }

        return "";
    }

    internal static bool ValidDependencies(string dependencies, int previousCount)
    {
        if (dependencies == "none")
            return true;

        var parents = dependencies.Split(',');
        return parents.Distinct(StringComparer.Ordinal).Count() == parents.Length && parents.All(number =>
            number.Length > 0 && number[0] != '0' && number.All(char.IsAsciiDigit) &&
            int.TryParse(number, out var index) && index <= previousCount);
    }
}
