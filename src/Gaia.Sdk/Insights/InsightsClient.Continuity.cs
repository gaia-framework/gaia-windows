using System.Text.Json;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Insights;

public sealed partial class InsightsClient
{
    private const string ContinuityPath = Root + "/continuity";

    public Task<InsightContinuity> GetContinuityAsync(InsightScope? scope = null, CancellationToken token = default) =>
        GetJsonAsync<InsightContinuity>(ContinuityPath + Query(scope, false, null, null), token);

    /// <summary>Change only the supplied account options. The returned view is for the requested scope.</summary>
    public Task<InsightContinuity> UpdateLearningAsync(int revision, InsightLearningUpdate update,
        InsightScope? scope = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (update == new InsightLearningUpdate())
            throw new ArgumentException("Choose at least one learning setting.", nameof(update));
        if (update.InvestigationLimit is < 0 or > 12)
            throw new ArgumentOutOfRangeException(nameof(update), "Choose 0 to 12 checks per day.");
        if (update.BriefingLength is not (null or "brief" or "detailed"))
            throw new ArgumentException("Choose brief or detailed spoken briefings.", nameof(update));
        if (update.TimeZone is { } zone && zone is not ("UTC" or "GMT") &&
            (!zone.Contains('/') || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var resolved) || !resolved.HasIanaId))
            throw new ArgumentException("Choose an IANA time zone or UTC.", nameof(update));
        if (update.WorkSchedule != null && InsightWorkday.ValidationError(update.WorkSchedule) is { } error)
            throw new ArgumentException(error, nameof(update));

        return SendJsonAsync<InsightContinuity>(HttpMethod.Post, ContinuityPath, new
        {
            revision, scope?.ProjectId, scope?.AssistantId, action = "settings",
            update.RememberFeedback, update.SmartCatchUp, update.BackgroundInvestigations, update.ReviewBehavior,
            update.InvestigationLimit, update.SpokenBriefings, update.BriefingLength, update.WorkSchedule, update.TimeZone
        }, token);
    }

    /// <summary>Confirm a connection, exclude it from this goal or restore it for consideration.</summary>
    public Task<InsightContinuity> ReviewSituationLinkAsync(int revision, string id, string itemId, string decision,
        InsightScope? scope = null, CancellationToken token = default) =>
        ReviewSituationEvidenceAsync(revision, id, itemId, decision, null, null, scope, token);

    /// <summary>Review the current evidence before attaching a relationship to a goal.</summary>
    public Task<InsightContinuity> ReviewSituationEvidenceAsync(int revision, string id, string itemId, string decision,
        int? itemRevision, string? relation, InsightScope? scope = null, CancellationToken token = default)
    {
        if (itemRevision.HasValue)
            ArgumentOutOfRangeException.ThrowIfNegative(itemRevision.Value);

        if (relation != null && (decision != "confirm" || itemRevision == null ||
            relation is not ("relatesTo" or "dependsOn" or "blocks" or "supports" or "verifies" or "supersedes" or "fulfills")))
            throw new ArgumentException("Confirm a supported relationship against the reviewed insight.", nameof(relation));

        if (!Guid.TryParseExact(id, "D", out _))
            throw new ArgumentException("Choose a valid goal ID.", nameof(id));
        if (!Guid.TryParseExact(itemId, "D", out _))
            throw new ArgumentException("Choose a valid insight ID.", nameof(itemId));
        if (decision is not ("confirm" or "exclude" or "restore"))
            throw new ArgumentException("Choose confirm, exclude or restore.", nameof(decision));

        return SendJsonAsync<InsightContinuity>(HttpMethod.Post, ContinuityPath, new
        {
            revision, scope?.ProjectId, scope?.AssistantId, action = "situation_link", id, itemId, decision, itemRevision, relation
        }, token);
    }

    public Task<InsightContinuity> SaveGoalAsync(int revision, InsightGoalUpdate goal,
        InsightScope? scope = null, CancellationToken token = default)
    {
        ValidateGoal(goal);

        var payload = JsonSerializer.SerializeToNode(new
        {
            revision, scope?.ProjectId, scope?.AssistantId, action = "save_goal",
            goal.Id, goal.Title, goal.State, goal.Steps
        }, GaiaJson.Options)!.AsObject();

        if (goal.HasTargetAt)
            payload["targetAt"] = Instant(goal.TargetAt);

        for (var i = 0; i < goal.Steps.Count; i++)
            if (goal.Steps[i].HasMinutes && goal.Steps[i].Minutes == null)
                payload["steps"]![i]!["minutes"] = null;

        return SendJsonAsync<InsightContinuity>(HttpMethod.Post, ContinuityPath, payload, token);
    }

    private static void ValidateGoal(InsightGoalUpdate goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        if (goal.Id != null)
            ArgumentException.ThrowIfNullOrWhiteSpace(goal.Id);
        if (goal.State is not ("active" or "paused" or "completed"))
            throw new ArgumentException("Invalid goal state.", nameof(goal));
        if (string.IsNullOrWhiteSpace(goal.Title) || goal.Title.Length > 100)
            throw new ArgumentException("Use a title of 1 to 100 characters.", nameof(goal));
        if (goal.Steps is not { Count: >= 1 and <= 10 } ||
            goal.Steps.Any(step => string.IsNullOrWhiteSpace(step.Label) || step.Label.Length > 180))
            throw new ArgumentException("Use 1 to 10 milestones of 1 to 180 characters each.", nameof(goal));

        if (goal.Steps.Any(step => step.Minutes is < 1 or > 4800))
            throw new ArgumentOutOfRangeException(nameof(goal), "Use 1 to 4800 minutes for each estimate.");
    }

    public Task<InsightContinuity> DeleteGoalAsync(int revision, string id, InsightScope? scope = null,
        CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return SendJsonAsync<InsightContinuity>(HttpMethod.Post, ContinuityPath,
            new { revision, scope?.ProjectId, scope?.AssistantId, action = "delete_goal", id }, token);
    }

    /// <summary>Forget a single feedback signal, or all signals in this destination if the ID is omitted.</summary>
    public Task<InsightContinuity> ResetSignalsAsync(int revision, string? id = null, InsightScope? scope = null,
        CancellationToken token = default)
    {
        if (id != null)
            ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return SendJsonAsync<InsightContinuity>(HttpMethod.Post, ContinuityPath,
            new { revision, scope?.ProjectId, scope?.AssistantId, action = "reset", id }, token);
    }
}
