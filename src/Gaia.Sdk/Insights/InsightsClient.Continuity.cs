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

        return SendJsonAsync<InsightContinuity>(HttpMethod.Post, ContinuityPath, new
        {
            revision, scope?.ProjectId, scope?.AssistantId, action = "settings",
            update.RememberFeedback, update.SmartCatchUp, update.BackgroundInvestigations, update.ReviewBehavior
        }, token);
    }

    public Task<InsightContinuity> SaveGoalAsync(int revision, InsightGoalUpdate goal,
        InsightScope? scope = null, CancellationToken token = default)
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

        return SendJsonAsync<InsightContinuity>(HttpMethod.Post, ContinuityPath, new
        {
            revision, scope?.ProjectId, scope?.AssistantId, action = "save_goal",
            goal.Id, goal.Title, goal.State, goal.Steps
        }, token);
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
