using System.Text.Json;

namespace Gaia.Sdk.Insights;

public sealed record InsightRecommendation(string Title, int EstimatedMinutes, string EstimateSource, string Reason,
    string? GoalId = null, string? ItemId = null, string? Step = null);

public sealed record InsightNextAction(int Revision, DateTimeOffset AsOf, int AvailableMinutes, string Status,
    InsightRecommendation? Recommendation, IReadOnlyList<string> Limitations);

public sealed record InsightAffectedGoal(string GoalId, string Title, string Before, string After);

public sealed record InsightComparison(int Revision, DateTimeOffset AsOf, string Assumption, InsightOutlook? Current,
    InsightOutlook? Proposed, IReadOnlyList<InsightAffectedGoal> Affected, IReadOnlyList<string> Limitations);

/// <summary>A single hypothetical change. Milestone numbers begin at one.</summary>
public abstract record InsightScenario
{
    private InsightScenario() { }

    public sealed record DelayStart(DateTimeOffset StartAt) : InsightScenario;

    public sealed record Target(DateTimeOffset TargetAt) : InsightScenario;

    public sealed record Busy(DateTimeOffset StartAt, DateTimeOffset EndAt) : InsightScenario;

    public sealed record Effort(int Step, int Minutes) : InsightScenario;

    public sealed record Dependency(DateTimeOffset AvailableAt) : InsightScenario;

    public sealed record Prioritize(string BeforeGoalId) : InsightScenario;
}

public sealed partial class InsightsClient
{
    /// <summary>Review what fits now with at most one optional time constraint.</summary>
    public async Task<InsightNextAction> GetNextActionAsync(int revision, InsightScope? scope = null,
        int? availableMinutes = null, DateTimeOffset? availableUntil = null, string? goalId = null, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        if (goalId != null && !Guid.TryParseExact(goalId, "D", out _))
            throw new ArgumentException("Choose a valid goal ID.", nameof(goalId));
        if (availableMinutes is < 1 or > 1440)
            throw new ArgumentOutOfRangeException(nameof(availableMinutes));
        if (availableMinutes.HasValue && availableUntil.HasValue)
            throw new ArgumentException("Choose a duration or end time.", nameof(availableUntil));

        var result = await SendScopedAsync<InsightNextAction>(HttpMethod.Post, Root + "/planning/next", new
        {
            revision, scope?.ProjectId, scope?.AssistantId, goalId, availableMinutes, availableUntil = Instant(availableUntil)
        }, token);
        if (result.Revision != revision || result.AsOf == default || result.Limitations == null ||
            result.AvailableMinutes < 0 || result.Status is not ("recommended" or "no_fit" or "uncertain") ||
            result.Status == "recommended" && (result.Recommendation is not { EstimatedMinutes: > 0 } action ||
                action.EstimatedMinutes > result.AvailableMinutes || action.EstimatedMinutes > availableMinutes ||
                action.EstimatedMinutes > 1440 || string.IsNullOrWhiteSpace(action.Title) ||
                string.IsNullOrWhiteSpace(action.Reason) || action.EstimateSource is not ("owner" or "history" or "default") ||
                goalId != null && !string.Equals(action.GoalId, goalId, StringComparison.OrdinalIgnoreCase)))
            throw new JsonException("The recommendation is incomplete or out of date.");

        return result;
    }

    /// <summary>Compare two forecasts from one snapshot. No changes are saved.</summary>
    public async Task<InsightComparison> CompareForecastAsync(int revision, string goalId, InsightScenario scenario,
        InsightScope? scope = null, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        if (!Guid.TryParseExact(goalId, "D", out var id))
            throw new ArgumentException("Choose a valid goal ID.", nameof(goalId));

        object change = scenario switch
        {
            InsightScenario.DelayStart delay => new { type = "delay_start", startAt = Instant(delay.StartAt) },
            InsightScenario.Target target => new { type = "target", targetAt = Instant(target.TargetAt) },
            InsightScenario.Busy busy when busy.StartAt < busy.EndAt =>
                new { type = "busy", startAt = Instant(busy.StartAt), endAt = Instant(busy.EndAt) },
            InsightScenario.Effort { Step: >= 1 and <= 10, Minutes: >= 1 and <= 1440 } effort =>
                new { type = "effort", effort.Step, effort.Minutes },
            InsightScenario.Dependency dependency => new { type = "dependency", availableAt = Instant(dependency.AvailableAt) },
            InsightScenario.Prioritize priority when Guid.TryParseExact(priority.BeforeGoalId, "D", out var other) && other != id =>
                new { type = "prioritize", priority.BeforeGoalId },
            _ => throw new ArgumentException("Check the interval, milestone or comparison goal.", nameof(scenario))
        };

        var result = await SendScopedAsync<InsightComparison>(HttpMethod.Post, Root + "/planning/scenario", new
        {
            revision, scope?.ProjectId, scope?.AssistantId, goalId, scenario = change
        }, token);
        if (result.Revision != revision || result.AsOf == default || result.Affected == null ||
            result.Limitations == null || string.IsNullOrWhiteSpace(result.Assumption) ||
            !ValidOutlook(result.Current) || !ValidOutlook(result.Proposed) ||
            result.Affected.Any(item => item == null || string.IsNullOrWhiteSpace(item.Title) ||
                string.IsNullOrWhiteSpace(item.Before) || string.IsNullOrWhiteSpace(item.After) ||
                !Guid.TryParseExact(item.GoalId, "D", out _)))
            throw new JsonException("The comparison is incomplete or out of date.");

        return result;
    }

    private static bool ValidOutlook(InsightOutlook? outlook) => outlook == null ||
        outlook is { Status: "on_track" or "at_risk" or "behind" or "uncertain", Summary: not null, Next: not null,
            Facts: not null, Risks: not null, EvidenceIds: not null, Milestones: not null } &&
        outlook.Milestones.All(step => step is { Label: not null, Minutes: >= 1 and <= 4800 });
}
