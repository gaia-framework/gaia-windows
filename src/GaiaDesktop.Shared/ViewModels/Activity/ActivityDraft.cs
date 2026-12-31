using Gaia.Sdk.Activity;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed record ActivityDraft(
    string Objective, string Steps, string Permission,
    ActivityDestination Destination, int? Days, string? GoalId = null, AssignmentRevision? Replaces = null,
    bool DestinationLocked = false, int? ChangeLimit = null)
{
    public static IReadOnlyList<string> Permissions(DelegationCapabilities? capabilities)
    {
        if (capabilities is not { Enabled: true, Mode: "execute" or "prepare" or "observe" })
            return [];

        if (capabilities.Mode == "observe")
            return ["track"];

        var available = new List<string> { "track", "prepare" };
        if (capabilities.Mode != "execute" || capabilities.Frozen)
            return available;

        var releaseEnabled = ReleaseOperation.Known.Any(action => action.Allowed(capabilities));
        if (capabilities.Workflows || capabilities.Reminders || releaseEnabled)
            available.Add("review");

        if (capabilities.Reminders && capabilities.SelectedReminders)
            available.Add("selected");

        if (capabilities.Releases && releaseEnabled)
            available.Add("release");

        return available;
    }

    public static string? DraftTarget(string steps)
    {
        if (steps.Trim().Split(' ') is not ["apply-patch", var repository, _, _, var branch] ||
            steps.Trim().Any(char.IsControl) || !branch.StartsWith("gaia/", StringComparison.Ordinal))
            return null;

        return $"draft-pr {repository} {branch}";
    }

    public static bool ValidBase(string source, string target)
    {
        if (target.Length is 0 or > 91 || source.EndsWith(" " + target, StringComparison.Ordinal) ||
            target[0] is '/' or '.' || target[^1] is '/' or '.')
            return false;

        return target.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/') &&
            !target.Contains("..", StringComparison.Ordinal) && !target.Contains("//", StringComparison.Ordinal);
    }

    internal DelegationProposal Proposal(DateTimeOffset now) =>
        new(Objective.Trim(), Permission, Lines(), Days is { } days ? now.AddDays(days) : null,
            Destination.ProjectId, Destination.AssistantId, GoalId, Replaces) { ChangeLimit = ChangeLimit };

    public string Validate(DelegationCapabilities? capabilities)
    {
        if (ChangeLimit is < 0 or > 16)
            return "Use a whole number from 0 to 16 for this assignment’s change limit.";

        if (!Permissions(capabilities).Contains(Permission))
            return "Choose an available permission.";

        if (string.IsNullOrWhiteSpace(Objective))
            return "Describe what GAIA should achieve.";

        if (Objective.Trim().Length > 500)
            return "Keep the objective within 500 characters.";

        var lines = Lines();
        if (PersonalStepError(lines) is { } error)
            return error;

        if (lines.Length > capabilities!.MaxSteps)
            return $"Use up to {capabilities.MaxSteps} steps, one per line.";

        if (Permission == "release" && Replaces != null)
            return "Create a new plan to authorize a release.";

        if (lines.Any(s => s.Length > 512))
            return "Keep each step within 512 characters.";

        if (lines.Distinct(StringComparer.Ordinal).Count() != lines.Length)
            return "Remove repeated steps.";

        if (Days is <= 0 or > 90)
            return "Choose when this assignment should expire.";

        return "";
    }

    private string? PersonalStepError(string[] lines)
    {
        var personal = Destination is { ProjectId: null, AssistantId: null };
        if (!personal && lines.Any(line => line.StartsWith("appointment ", StringComparison.Ordinal)))
            return "Choose Personal or remove the appointment check before changing destinations.";

        if (Permission != "selected")
            return null;

        if (Replaces != null || !personal)
            return "Choose Personal and create a new assignment to authorize one reminder.";

        if (lines.Length == 0 || !lines[^1].StartsWith("remind ", StringComparison.Ordinal) ||
            lines[..^1].Any(line => line.Split(' ')[0] is "remind" or "workflow" or "draft-pr"))
            return "End with one reminder and no other changes. Use remind followed by a UTC timestamp and the reminder text.";

        return null;
    }

    private string[] Lines() => Steps.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
