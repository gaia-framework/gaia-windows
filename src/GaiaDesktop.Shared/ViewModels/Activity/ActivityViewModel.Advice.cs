using Gaia.Sdk.Activity;

namespace GaiaDesktop.Shared.ViewModels.Activity;

public sealed partial class ActivityViewModel
{
    public bool CanReviewAdvice => CanOpenBriefing && Briefing?.CanReviewAdvice == true;

    public async Task<ActivityAdviceResult?> ReviewAdviceAsync(ActivityBriefing reviewed, string? draft,
        ActivityRoutine? routine, CancellationToken token)
    {
        if (!CanAct || !ReferenceEquals(reviewed, Briefing) || !reviewed.CanReviewAdvice)
            return null;

        if (!TryGetAdviceSubject(reviewed, draft, routine, out var assignmentId))
            return null;

        ActivityAdviceResult? result = null;
        await RunAsync(async () =>
        {
            var response = await client.GetAdviceAsync(reviewed.State.Revision, reviewed.Destination.Scope,
                assignmentId, routine?.Id, draft == null ? null : ActivityPlanEditor.Lines(draft),
                draft == null ? null : reviewed.State.Plan?.Id, token);
            Check(token);
            if (reviewed == Briefing && (assignmentId == null || Selected?.Assignment?.SourceId == assignmentId))
                result = response;
        }, token);

        return result;
    }

    private bool TryGetAdviceSubject(ActivityBriefing reviewed, string? draft, ActivityRoutine? routine, out string? assignmentId)
    {
        assignmentId = null;
        if (draft != null)
        {
            if (routine != null || reviewed.Editor == null)
                return false;

            Message = ActivityPlanEditor.ValidateLines(draft, Math.Min(16, Capabilities?.MaxSteps ?? 16));
            if (Message.Length != 0)
                return false;
        }
        else if (routine != null)
        {
            if (!reviewed.Routines.Any(row => ReferenceEquals(row.Routine, routine)))
                return false;
        }
        else
        {
            if (Selected?.Assignment is not { } item || !reviewed.Destination.Includes(item))
                return false;

            assignmentId = item.SourceId;
        }

        return true;
    }

    public async Task<ActivityRow?> ReviewExampleAsync(ActivityBriefing reviewed, ActivityAdvice advice,
        ActivityAdviceExample example, CancellationToken token)
    {
        if (!CanAct || reviewed != Briefing || !reviewed.CanReviewAdvice ||
            !advice.Examples.Contains(example) || !Guid.TryParseExact(example.AssignmentId, "D", out _))
            return null;

        ActivityRow? row = null;
        await RunAsync(async () =>
        {
            var assignment = await client.GetAsync(example.AssignmentId, token);
            Check(token);
            if (reviewed == Briefing && reviewed.Destination.Includes(assignment) && assignment.SourceId == example.AssignmentId)
                row = new ActivityRow(assignment, reviewed.Destination.Label);
        }, token);

        return row;
    }

    public string? SuggestedCheck(ActivityBriefing reviewed, ActivityAdvice advice, string draft)
    {
        if (!CanAct || reviewed != Briefing || !reviewed.CanReviewAdvice || reviewed.Editor == null ||
            Capabilities is not { } policy || advice.Check is not { Length: <= 240 } check ||
            check.Split(' ', 4) is not ["build", var repository, var commit, var name] ||
            name.EndsWith(' ') || check.Contains("  ", StringComparison.Ordinal) ||
            name.Any(c => c != ' ' && (char.IsWhiteSpace(c) || c == '\uFEFF')) ||
            ReleaseStep.Available(policy, false).FirstOrDefault(item => item.Kind == "build") is not { } step)
            return null;

        var lines = ActivityPlanEditor.Lines(draft);
        if (lines.Length >= Math.Min(16, policy.MaxSteps) || !DraftBuildTarget.Matches(lines, repository, commit, check))
            return null;

        // No relative references or actions from advice. Only an exact commit and a named build.
        var fields = new Dictionary<ReleaseField, string>
        {
            [ReleaseField.Repository] = repository,
            [ReleaseField.Commit] = commit,
            [step.Fields[1]] = name
        };
        return step.Build(fields, [], out _) == check ? check : null;
    }
}
