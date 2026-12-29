using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightsViewModel
{
    public Task RecommendAsync(InsightContinuityPanel panel, int? minutes, DateTimeOffset? until, string? goalId, CancellationToken token) =>
        RunAsync(async () =>
        {
            if (Tab != InsightTab.Continuity || !CanUseContinuity || panel != Continuity || panel.Planning == null ||
                goalId != null && !panel.Goals.Any(goal => goal.CanCompare && goal.Data.Id == goalId))
                return;

            panel.Planning.Clear();
            var result = await client.GetNextActionAsync(panel.Revision, Scope, minutes, until, goalId, token);
            Check(token);
            if (panel == Continuity)
                panel.Planning.Next = new(result, panel, goalId);
        }, token);

    public Task CompareAsync(InsightContinuityPanel panel, InsightGoalCard goal, InsightScenario change, CancellationToken token) =>
        RunAsync(async () =>
        {
            if (Tab != InsightTab.Continuity || !CanUseContinuity || panel != Continuity || panel.Planning == null ||
                !goal.CanCompare || !panel.Goals.Any(card => ReferenceEquals(card, goal)))
                return;

            panel.Planning.Clear();
            var result = await client.CompareForecastAsync(panel.Revision, goal.Data.Id, change, Scope, token);
            Check(token);
            if (panel == Continuity)
                panel.Planning.Comparison = new(result, goal, panel.PlanningZone ?? TimeZoneInfo.Utc);
        }, token);
}

public sealed partial class InsightPlanning : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    public partial InsightNextCard? Next { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasComparison))]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    public partial InsightComparisonCard? Comparison { get; internal set; }

    public bool HasResult => HasComparison || HasNext;

    public bool HasNext => Next != null;

    public bool HasComparison => Comparison != null;

    public void Clear()
    {
        Comparison = null;
        Next = null;
    }
}

public sealed class InsightNextCard(InsightNextAction data, InsightContinuityPanel panel, string? goalId = null)
{
    private readonly InsightRecommendation? action = data.Status == "recommended" ? data.Recommendation : null;

    private readonly TimeZoneInfo zone = panel.PlanningZone ?? TimeZoneInfo.Utc;

    private static string Duration(int minutes) => minutes == 1 ? "1 minute" : $"{minutes:N0} minutes";

    private readonly string selectedGoal = panel.Goals.FirstOrDefault(item => item.Data.Id == goalId)?.Title ?? "";

    internal InsightNextCard ForPanel(InsightContinuityPanel current) => new(data, current, goalId);

    public string Focus
    {
        get
        {
            var goal = action?.Step is { Length: > 0 } ? action.Title : selectedGoal;
            return goal == Title ? "" : goal;
        }
    }

    public string Summary => (data.Status == "uncertain" ? "Available time is uncertain" :
        $"{Duration(data.AvailableMinutes)} available") + $" · As of {TimeZoneInfo.ConvertTime(data.AsOf, zone):g} ({zone.Id})";

    public string Title
    {
        get
        {
            if (action?.Step is { Length: > 0 } step)
                return step;

            return action?.Title ?? (data.Status == "no_fit"
                ? "No outstanding step clearly fits this window." : "There isn’t enough evidence to recommend a step.");
        }
    }

    public string Estimate => action == null ? "" : $"About {Duration(action.EstimatedMinutes)} · " +
        (action.EstimateSource switch
        {
            "owner" => "Your estimate",
            "history" => "Based on past work",
            _ => "Default estimate"
        });

    public string Reason => action?.Reason ?? "";

    public string LimitationsLabel => data.Limitations.Count > 0 ? "What to keep in mind" : "";

    public IReadOnlyList<string> Limitations => data.Limitations;

    public IReadOnlyList<InsightRelatedItem> Evidence =>
        action?.ItemId is { } id && panel.Contains(id) ? [new(id, "Review evidence", $"Open evidence for {Title}")] : [];
}

public sealed class InsightComparisonCard(InsightComparison data, InsightGoalCard goal, TimeZoneInfo zone)
{
    public InsightGoalCard Goal => goal;

    internal InsightComparisonCard ForPanel(InsightContinuityPanel current) =>
        new(data, current.Goals.First(card => card.Data.Id == goal.Data.Id), current.PlanningZone ?? TimeZoneInfo.Utc);

    public string Title => $"What if · {goal.Data.Title}";

    public string Assumption => data.Assumption;

    public string AsOf => $"Preview only · Nothing saved · As of {TimeZoneInfo.ConvertTime(data.AsOf, zone):g} ({zone.Id})";

    public InsightOutlookCard? Current { get; } = data.Current == null ? null : new(data.Current, goal.Situation?.Evidence ?? [], zone)
        { EvidenceLabel = "Current plan and supporting evidence" };

    public InsightOutlookCard? Proposed { get; } = data.Proposed == null ? null : new(data.Proposed, goal.Situation?.Evidence ?? [], zone)
        { EvidenceLabel = "Hypothetical plan and supporting evidence" };

    public string CurrentLabel => Current == null ? "Current · Forecast unavailable" : "Current";

    public string ProposedLabel => Proposed == null ? "Hypothetical · Forecast unavailable" : "Hypothetical";

    public bool HasCurrent => Current != null;

    public bool HasProposed => Proposed != null;

    public string AffectedLabel => data.Affected.Count == 0 ? "" : "Impact on other goals";

    public IReadOnlyList<string> Affected { get; } = data.Affected
        .Select(item => $"{item.Title} · {InsightOutlookCard.StatusLabel(item.Before)} → {InsightOutlookCard.StatusLabel(item.After)}").ToArray();

    public string LimitationsLabel => data.Limitations.Count > 0 ? "What to keep in mind" : "";

    public IReadOnlyList<string> Limitations => data.Limitations;
}
