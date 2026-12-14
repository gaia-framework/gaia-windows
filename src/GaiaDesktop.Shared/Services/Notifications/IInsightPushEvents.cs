namespace GaiaDesktop.Shared.Services.Notifications;

public interface IInsightPushEvents
{
    event Func<string, Task>? InsightReceived;
}

public enum InsightChange { Items, Preferences, Review, Withdrawal }

public interface IInsightUpdates
{
    event Action<InsightChange>? InsightsChanged;

    void InvalidateInsights(InsightChange change);
}
