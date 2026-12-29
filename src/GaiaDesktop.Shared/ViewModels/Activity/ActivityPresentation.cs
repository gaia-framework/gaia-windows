using System.Globalization;
using Gaia.Sdk.Activity;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed record ActivityDestination(string Label, string? ProjectId = null, string? AssistantId = null)
{
    public ActivityScope Scope => new(ProjectId, AssistantId);

    public bool Includes(ActivityItem item) => ProjectId == item.ProjectId && AssistantId == item.AssistantId;
}

public sealed record ActivityOrigin(string? ProjectId, string? AssistantId, string? GoalId = null,
    string? Objective = null, IReadOnlyList<string>? Steps = null);

public sealed record ActivityDecision(string Command, string Label, string? Warning = null)
{
    public bool IsFeedback => Command is "wrong_result" or "already_resolved" or "bad_timing" or "wrong_context";

    public static ActivityDecision? For(string value) => value switch
    {
        "audit" => new(value, "Check daily", "Recheck this result daily until the assignment expires. These checks cannot repeat the action."),
        "acknowledge" => new(value, "Acknowledge reminder"),
        "wrong_result" => new(value, "Wrong result"),
        "already_resolved" => new(value, "Already resolved"),
        "bad_timing" => new(value, "Bad timing"),
        "wrong_context" => new(value, "Wrong context"),
        "start" => new(value, "Start assignment", "Start only the steps and permissions listed in this plan."),
        "authorize" => new(value, "Authorize once", "GAIA may schedule this exact personal reminder once, without asking again, when the checks pass before expiry. Pausing or freezing cancels this permission."),
        "check" => new(value, "Check again"),
        "pause" => new(value, "Pause"),
        "resume" => new(value, "Resume", "GAIA can continue checking this plan. Paused permissions stay revoked."),
        "confirm" => new(value, "Confirm step", "Confirm only if you completed this step. This records your confirmation."),
        "approve" => new(value, "Review change", "Allow just this change on this version of the plan."),
        "reject" => new(value, "Decline", "Decline this proposed change."),
        "stop" => new(value, "Stop", "End this assignment. Completed changes will remain in place."),
        _ => null
    };
}

public sealed record ActivityEvidence(DelegationStep Step, int Number)
{
    public string Dependencies => Step.DependsOn switch
    {
        null => "",
        { Count: 0 } => "Independent step",
        var numbers => $"After {(numbers.Count == 1 ? "step" : "steps")} {string.Join(", ", numbers)}"
    };

    private string? OperationTitle => Operation?.Title ?? ReleaseStep.Caption(Step.Kind);

    public string Title
    {
        get
        {
            var caption = $"{Number}. {OperationTitle ?? Step.Label}";
            if (Step.Kind == "appointment" &&
                DateTimeOffset.TryParse(Step.Label.Split(' ')[^1], CultureInfo.InvariantCulture, DateTimeStyles.None, out var starts))
                return $"{Number}. Calendar check · {starts.LocalDateTime:g} local time";

            if (Step.Kind is not ("remind" or "wait"))
                return caption;

            var fields = Step.Label.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || !DateTimeOffset.TryParse(fields[1], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date))
                return caption;

            var label = Step.Kind == "remind" ? "Personal reminder" : "Wait until";
            var text = fields.Length > 2 ? $" · {fields[2]}" : "";
            return $"{Number}. {label} · {date.LocalDateTime:g} local time{text}";
        }
    }

    public string Evidence => Step.VerifiedAt is { } date
        ? $"{ActivityRow.Label(Step.Status)}  ·  {date.LocalDateTime:g}"
        : ActivityRow.Label(Step.Status);

    public bool HasWorkflow => Step.Kind == "workflow" && Guid.TryParse(Step.ExecutionId, out _);

    public bool HasPatch => ReleaseOperation.ReadablePatch(Step);

    public ReleaseOperation? Operation => Step.Kind == "provenance" ? ReleaseOperation.Provenance : ReleaseOperation.Find(Step.Kind);

    public string Target => OperationTitle == null ? "" : Step.Label + Result;

    private string Result => Step is { Status: "verified", ExecutionId.Length: > 0 and <= 160 } &&
        !Step.ExecutionId.Any(char.IsControl) ? $"\nVerified result · {Step.ExecutionId}" : "";
}

public sealed record ActivityHistoryEntry(DelegationEvent Event)
{
    public string When => $"{Event.At.LocalDateTime:g}";
}

public sealed record ActivityRow(ActivityItem Item, string Destination)
{
    private const string PausedStatus = "paused";
    private const string ReleaseAction = "release";

    public string Source => Item.Source switch
    {
        "delegation" => "Assignment",
        "run" => "Run",
        "watcher" => "Watcher",
        "task" => "Scheduled task",
        "goal" => "Goal",
        "insight" => "Insight",
        "workflow" => "Workflow",
        _ => "Activity"
    };

    public string State => Label(Item.Status);

    public int Priority => Item.NeedsYou ? 0 : Item.Status switch
    {
        PausedStatus => 3,
        "waiting" or "blocked" or "monitoring" or "scheduled" => 2,
        _ => 1
    };

    public string Group => Priority switch { 0 => "Needs you", 2 => "Waiting", 3 => "Paused", _ => "Working" };

    public string Heading { get; init; } = "";

    public string Summary => $"{Source}  ·  {Destination}";

    public string Timing => Item.NextCheckAt is { } date && !Item.NeedsYou && Item.Status != PausedStatus
        ? $"Updated {Item.UpdatedAt.LocalDateTime:g}  ·  Next check {date.LocalDateTime:g}"
        : $"Updated {Item.UpdatedAt.LocalDateTime:g}";

    public string Progress => Item is { Done: >= 0, Total: > 0 } && Item.Done <= Item.Total
        ? $"{Item.Done} of {Item.Total} complete"
        : "";

    public string AccessibleTitle => $"{Heading} {Item.Title}. {Summary}. {State}. {Item.Detail}";

    public Assignment? Assignment => Item as Assignment;

    private string ChangeUsage
    {
        get
        {
            if (Item.ChangeLimit is not { } limit ||
                Assignment is { Permission: "track", ChangeLimit: 0, ChangesUsed: null or 0 })
            {
                return "";
            }

            var changes = Assignment?.Steps.Count(step =>
                step.Kind is "workflow" or "remind" || ReleaseOperation.Find(step.Kind) != null);
            var warning = changes > limit ? " · Further changes will pause at this limit." : "";
            return $"\nChanges used · {Item.ChangesUsed ?? 0} of {limit}{warning}";
        }
    }

    public string Terms => Assignment is { } plan
        ? $"{TermsLabel(plan)}  ·  Expires {plan.ExpiresAt.LocalDateTime:g}  ·  Revision {plan.Revision}{ChangeUsage}"
        : "";

    public IEnumerable<ActivityEvidence> Evidence => Assignment?.Steps.Select((step, i) => new ActivityEvidence(step, i + 1)) ?? [];

    public IEnumerable<ActivityHistoryEntry> History => Assignment?.Events.OrderByDescending(e => e.At)
        .Select(e => new ActivityHistoryEntry(e)) ?? [];

    public bool HasHistory => Assignment?.Events.Count > 0;

    public bool HasSteps => Assignment?.Steps.Count > 0;

    public bool CanRevise => Assignment is { Status: PausedStatus } plan && plan.Actions.Contains("resume") &&
        plan.Steps.All(s => s.AuthorizedAt == null && s.ExecutionId == null);

    public bool HasSource => Item.Source is "watcher" or "task" or "workflow" or "goal" or "insight" || Item.ConversationId != null;

    private IEnumerable<ActivityDecision> Available => Assignment?.Actions.Distinct().Select(command =>
    {
        if (command == "stop" && Item.Status == "completed")
            return new ActivityDecision("stop", "Stop follow-up checks", "End the follow-up checks. The recorded result and scheduled work will remain.");

        if (command == "authorize" && Assignment.Permission == ReleaseAction)
            return new ActivityDecision(command, "Review release plan", ReleaseOperation.Warning);

        return ActivityDecision.For(command);
    }).OfType<ActivityDecision>() ?? [];

    public IEnumerable<ActivityDecision> Decisions => Available.Where(option => !option.IsFeedback);

    public IEnumerable<ActivityDecision> Feedback => Available.Where(option => option.IsFeedback);

    public bool HasFeedback => Feedback.Any();

    internal static string Label(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "Status unavailable";

        return char.ToUpperInvariant(text[0]) + text[1..].Replace('_', ' ').Replace('-', ' ');
    }

    private static string TermsLabel(Assignment plan) => plan switch
    {
        { Permission: ReleaseAction, Status: PausedStatus or "review" } => "Release plan · Approve each remaining change",
        { Permission: ReleaseAction } => "Release plan",
        _ => PermissionLabel(plan.Permission)
    };

    public static string PermissionLabel(string permission) => permission switch
    {
        "track" => "Track only",
        "prepare" => "Prepare privately",
        "review" => "Ask before changes",
        "selected" => "Schedule one personal reminder",
        ReleaseAction => "Authorize this release plan",
        _ => "Permission unavailable"
    };
}
