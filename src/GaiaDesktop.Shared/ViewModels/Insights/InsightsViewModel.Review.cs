using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Insights;

namespace GaiaDesktop.Shared.ViewModels.Insights;

public sealed partial class InsightsViewModel
{
    private string? checkpoint;

    [ObservableProperty]
    public partial bool CanReview { get; private set; }

    [ObservableProperty]
    public partial string ReviewSummary { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanAcknowledge { get; private set; }

    [ObservableProperty]
    public partial InsightQuietWorkspace? Quiet { get; private set; }

    public Task AcknowledgeAsync(CancellationToken token) =>
        RunAsync(async () =>
        {
            if (Tab != InsightTab.CatchUp || !CanAcknowledge || checkpoint == null)
                return;

            var reviewedBatch = checkpoint;
            ClearCheckpoint();
            var count = await client.AcknowledgeCatchUpAsync(reviewedBatch, Scope, token);
            Check(token);
            CloseDetail();
            await ReloadAsync(token);
            Message = count == 1 ? "Reviewed one update. Read status is unchanged."
                : $"Reviewed {count} updates. Read status is unchanged.";
        }, token);

    public Task CompareQuietAsync(CancellationToken token) =>
        RunAsync(async () =>
        {
            if (Tab != InsightTab.Quiet || Quiet is not { } workspace)
                return;

            if (workspace.Draft() is not { } preview)
            {
                Message = $"Choose an activity level and a whole daily limit from 0 to {workspace.NotificationCeiling}.";
                return;
            }

            var result = await client.QuietAsync(Scope, preview, token);
            Check(token);
            if (Quiet == workspace && workspace.Draft() == preview)
                workspace.Update(result, compared: true);
        }, token);

    private async Task LoadQuietAsync(InsightPreferences saved, CancellationToken token)
    {
        var report = await client.QuietAsync(Scope, token: token);
        Check(token);

        var ceiling = InsightSettings.Limit(status?.NotificationCeiling);
        if (Quiet?.Revision == saved.Revision && Quiet.NotificationCeiling == ceiling)
            Quiet.Update(report);
        else
            Quiet = new(saved, report, ceiling);
    }

    private void ClearCheckpoint()
    {
        checkpoint = null;
        CanAcknowledge = false;
        ReviewSummary = "";
    }

    private async Task LoadCatchUpAsync(CancellationToken token)
    {
        var batch = await client.CatchUpAsync(Scope, token);
        Check(token);
        var rows = new List<InsightRow>();
        var groups = batch.Items
            .Where(item => InScope(item) && item.State == "active" && item.ExpiresAt > batch.AsOf)
            .DistinctBy(item => item.Id)
            .GroupBy(item =>
            {
                if (item.Urgent)
                    return 0;

                if (item.Classification == "suggestion")
                    return 2;

                return 1;
            })
            .OrderBy(group => group.Key);

        foreach (var group in groups)
        {
            var title = group.Key switch { 0 => "Urgent", 1 => "For review", _ => "Suggestions" };
            rows.AddRange(group.Select((item, index) => new InsightRow(item)
            {
                GroupHeading = index == 0 ? $"{title} · {group.Count()}" : ""
            }));
        }

        Rows = rows;
        EmptyMessage = rows.Count == 0 ? EmptyText(Tab) : "";
        ReviewSummary = CatchUpSummary(batch, rows.Count);

        // A checkpoint covers the entire batch. Never acknowledge a filtered or incomplete response.
        checkpoint = rows.Count > 0 && rows.Count == batch.Items.Count ? batch.Checkpoint : null;
        CanAcknowledge = !string.IsNullOrWhiteSpace(checkpoint);
    }

    private static string CatchUpSummary(InsightCatchUp batch, int visibleCount)
    {
        var lastReview = batch.LastVisitAt is { } visit ? $"Last reviewed {visit.ToLocalTime():g}" : "First review";
        var count = visibleCount == 1 ? "1 new or changed update" : $"{visibleCount} new or changed updates";
        var rest = batch.Remaining > 0 ? $" · {batch.Remaining} more after this batch" : "";
        return $"{count} · {lastReview}{rest}";
    }
}
