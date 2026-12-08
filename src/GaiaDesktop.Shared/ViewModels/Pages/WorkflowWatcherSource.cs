using Gaia.Sdk.Workflows;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed record WorkflowWatcherSource(string WatcherId, string? CheckId)
{
    public static WorkflowWatcherSource? From(WorkflowOrigin? origin, IReadOnlyList<WorkflowBinding> bindings)
    {
        if (origin is null || string.IsNullOrWhiteSpace(origin.SourceId)) return null;
        if (!string.IsNullOrWhiteSpace(origin.WatcherCheckId))
            return new WorkflowWatcherSource(origin.SourceId, origin.WatcherCheckId);

        var source = bindings.FirstOrDefault(binding => binding.Id == origin.Id)?.Source;
        if (source?["kind"]?.ToString() != "watcher" || source["id"]?.ToString() != origin.SourceId) return null;

        // Older per-item deliveries stored a digest of the check and item IDs.
        var perMatch = source["mode"]?.ToString() is null or "per-match";
        var checkId = perMatch && !string.IsNullOrWhiteSpace(origin.EventId) ? origin.EventId : null;
        return new WorkflowWatcherSource(origin.SourceId, checkId);
    }
}
