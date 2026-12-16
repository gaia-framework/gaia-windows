using System.Globalization;
using Gaia.Sdk.Activity;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed record AppointmentChoice(string Label, string Display);

public sealed partial class ActivityViewModel
{
    public async Task<(IReadOnlyList<AppointmentChoice> Options, string Note)> AppointmentsAsync(
        ActivityDestination destination, CancellationToken token)
    {
        if (!CanAct || !CanDelegate || destination is not { ProjectId: null, AssistantId: null })
            return ([], "Choose Personal to add a calendar check.");

        try
        {
            var result = await client.AppointmentsAsync(token);
            Check(token);
            var options = result.Items.Where(ValidAppointment).OrderBy(a => a.StartsAt)
                .Select(a => new AppointmentChoice(a.Label, $"{a.StartsAt.LocalDateTime:g} · {a.Title}"))
                .ToList();
            if (result.Incomplete || options.Count < result.Items.Count)
                return (options, "Some calendar entries are unavailable. Check your calendar access in Insights.");

            return (options, options.Count == 0
                ? "No appointments in the next seven days. Check the calendars selected in Insights."
                : "Local times · Only the appointment reference and time are added.");
        }
        catch (Exception)
        {
            return ([], "Couldn’t load appointments. Check the connection and calendar access in Insights.");
        }
    }

    private bool ValidAppointment(DelegationAppointment item)
    {
        if (item.Label.Length > 240 || item.Label.Any(char.IsControl) ||
            item.Label.Split(' ') is not ["appointment", var key, var version, var timestamp])
            return false;

        var known = Guid.TryParseExact(key, "D", out _) ||
            key.Length == 43 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        return known && version.Length is > 0 and <= 15 && version[0] != '0' && version.All(char.IsAsciiDigit) &&
            DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) &&
            start == item.StartsAt && start > Now && start <= Now.AddDays(7);
    }

    public ActivityDraft? PatchDraft(ActivityEvidence evidence)
    {
        if (!CanAct || Selected?.Assignment is not { Status: "completed", Result.Length: > 0 } plan ||
            !Guid.TryParseExact(plan.SourceId, "D", out var id) || evidence.Step.Kind != "patch" ||
            !evidence.HasPatch || evidence.Number < 1 || evidence.Number > plan.Steps.Count ||
            plan.Steps[evidence.Number - 1] != evidence.Step || !AllowedEffect("apply-patch"))
            return null;

        var line = evidence.Step.Label;
        if (line.StartsWith("after ", StringComparison.Ordinal))
            line = line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..];

        if (line.Split(' ') is not ["patch", var repo, _, _, ..] || repo.Any(char.IsControl))
            return null;

        var suffix = id.ToString("N")[..8];
        var target = $"apply-patch {repo} {id:D} {evidence.Number} gaia/deps-{suffix}-{evidence.Number}";
        return new($"Apply reviewed dependency changes to {repo}", target, "review",
            Resolve(plan.ProjectId, plan.AssistantId), null, DestinationLocked: true);
    }

    public async Task<string?> ReadPatchAsync(ActivityEvidence evidence, CancellationToken token)
    {
        if (!CanAct || !evidence.HasPatch || Selected?.Assignment is not { } reviewed ||
            evidence.Number < 1 || evidence.Number > reviewed.Steps.Count ||
            reviewed.Steps[evidence.Number - 1] != evidence.Step)
            return null;

        string? patch = null;
        await RunAsync(async () =>
        {
            var current = await client.GetAsync(reviewed.SourceId, token);
            Check(token);
            if (current.SourceId == reviewed.SourceId && current.Revision == reviewed.Revision &&
                current.ProjectId == reviewed.ProjectId && current.AssistantId == reviewed.AssistantId &&
                current.Steps.Count >= evidence.Number &&
                current.Steps[evidence.Number - 1] is { } step && ReleaseOperation.ReadablePatch(step) &&
                step.Kind == evidence.Step.Kind && step.Status == evidence.Step.Status &&
                step.Label == evidence.Step.Label && step.Patch == evidence.Step.Patch)
                patch = step.Patch;
            else
                Message = "The patch changed. Refresh Activity and review the current evidence.";
        }, token);
        return patch;
    }
}
