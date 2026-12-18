using System.Globalization;

namespace Gaia.Sdk.Activity;

/// <summary>Exactly one change to a previously read continuity view.</summary>
public sealed class ActivityChange
{
    private ActivityChange(object fields) => Fields = fields;

    internal object Fields { get; }

    public static ActivityChange MarkReviewed(ActivityContinuity view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view.Partial.Count > 0)
            throw new ArgumentException("Refresh incomplete sources before marking reviewed.", nameof(view));

        return new(new { action = "seen", asOf = Instant(view.AsOf) });
    }

    public static ActivityChange Settings(string alerts, bool learning)
    {
        if (alerts is not ("inbox" or "important" or "all"))
            throw new ArgumentException("Choose inbox, important or all.", nameof(alerts));

        return new(new { action = "settings", alerts, learning });
    }

    public static ActivityChange CreateObjective(string title, IReadOnlyList<string> milestones, DateTimeOffset? targetAt = null) =>
        new(new
        {
            action = "objective", title = Text(title, 200), milestones = Lines(milestones, 50, 300),
            targetAt = targetAt.HasValue ? Instant(targetAt.Value) : null
        });

    public static ActivityChange CreateLinkedObjective(string title, IReadOnlyList<string> milestones, string insightGoalId,
        DateTimeOffset? targetAt = null) =>
        new(new
        {
            action = "objective", title = Text(title, 200), milestones = Lines(milestones, 50, 300),
            targetAt = targetAt.HasValue ? Instant(targetAt.Value) : null, insightGoalId = Id(insightGoalId)
        });

    public static ActivityChange Planning(bool suggestPlans, bool autoReplan, bool suggestRoutines, int maxReplans)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxReplans);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxReplans, 10);

        return new(new { action = "planning", suggestPlans, autoReplan, suggestRoutines, maxReplans });
    }

    public static ActivityChange UpdateObjective(string goalId, string action)
    {
        if (action is not ("pause" or "resume" or "finish" or "deleteGoal" or "advance"))
            throw new ArgumentException("Choose a supported objective action.", nameof(action));

        return new(new { action, goalId = Id(goalId) });
    }

    public static ActivityChange SaveRoutine(AssignmentRevision assignment, string title)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(assignment.Revision);

        return new(new
        {
            action = "routine", assignmentId = Id(assignment.Id), assignmentRevision = assignment.Revision,
            title = Text(title, 200)
        });
    }

    public static ActivityChange DeleteRoutine(string routineId) =>
        new(new { action = "deleteRoutine", routineId = Id(routineId) });

    public static ActivityChange DismissAdvice(string adviceId) =>
        new(new { action = "dismissAdvice", adviceId = Id(adviceId) });

    public static ActivityChange ForgetLesson(string lessonId) =>
        new(new { action = "forget", lessonId = Id(lessonId) });

    public static ActivityChange PlanNextSteps(string objective, IReadOnlyList<string>? milestones = null) =>
        new(new
        {
            action = "plan", objective = Text(objective, 500),
            milestones = milestones == null ? null : Lines(milestones, 16, 300)
        });

    public static ActivityChange PlanObjective(string goalId) =>
        new(new { action = "plan", goalId = Id(goalId) });

    public static ActivityChange UseRoutine(string routineId) =>
        new(new { action = "plan", routineId = Id(routineId) });

    public static ActivityChange UseRoutine(string routineId, IReadOnlyDictionary<string, string> inputs) =>
        new(new { action = "plan", routineId = Id(routineId), inputs = Values(inputs) });

    public static ActivityChange EditRoutine(string routineId, int version, string title,
        IReadOnlyDictionary<string, string> defaults, bool enabled)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);

        return new(new
        {
            action = "editRoutine", routineId = Id(routineId), version, title = Text(title, 200),
            defaults = Values(defaults), enabled
        });
    }

    public static ActivityChange RestoreRoutine(string routineId, int version, int restoreVersion)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(version);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(restoreVersion);

        return new(new { action = "restoreRoutine", routineId = Id(routineId), version, restoreVersion });
    }

    private static Dictionary<string, string> Values(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        foreach (var (key, value) in values)
        {
            if (key.Length is < 2 or > 4 || key[0] != 'p' || key[1] == '0' || !key[1..].All(char.IsAsciiDigit))
                throw new ArgumentException("Use the routine’s parameter keys.", nameof(values));

            if (value == null || value.Length > 160 || value.Any(char.IsControl))
                throw new ArgumentException("Use one line of up to 160 characters per value.", nameof(values));
        }

        return new(values);
    }

    public static ActivityChange Replan(AssignmentRevision assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(assignment.Revision);

        return new(new { action = "plan", assignmentId = Id(assignment.Id), assignmentRevision = assignment.Revision });
    }

    /// <summary>Create a separate proposal for owner review. Starting requires a separate decision.</summary>
    public static ActivityChange ProposePlan(string planId, string title, IReadOnlyList<string> steps) =>
        new(new { action = "propose", planId = Id(planId), title = Text(title, 200), steps = Lines(steps, 16, 300) });

    public static ActivityChange DiscardPlan(string planId) =>
        new(new { action = "discard", planId = Id(planId) });

    private static string Instant(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    internal static string Id(string value) => Guid.TryParseExact(value, "D", out _)
        ? value : throw new ArgumentException("Use a valid UUID.", nameof(value));

    private static string Text(string value, int maximum)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > maximum)
            throw new ArgumentException($"Use 1 to {maximum} characters.", nameof(value));

        return value.Trim();
    }

    internal static string[] Lines(IReadOnlyList<string> lines, int maximum, int length)
    {
        if (lines == null || lines.Count < 1 || lines.Count > maximum ||
            lines.Any(line => string.IsNullOrWhiteSpace(line) || line.Any(char.IsControl)))
            throw new ArgumentException($"Use 1 to {maximum} separate lines.", nameof(lines));

        return lines.Select(line => Text(line, length)).ToArray();
    }
}
