using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using Gaia.Sdk.Watchers;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public static class WorkflowSourceCatalog
{
    public static bool IsTrusted(ConnectedDevice device) =>
        device.Trusted && device.RevokedAt is null && device.Status != "revoked";

    public static IEnumerable<string> Advertised(ConnectedDevice device, bool events)
    {
        if (!IsTrusted(device)) return [];
        IEnumerable<string> names = events
            ? (device.SupportedEvents ?? []).Concat(device.LatestConnection?.SupportedEvents ?? [])
                .Concat((device.EventDescriptors ?? []).Select(item => item.Event))
                .Concat((device.LatestConnection?.EventDescriptors ?? []).Select(item => item.Event))
            : (device.SupportedActions ?? []).Concat(device.LatestConnection?.SupportedActions ?? [])
                .Concat((device.ActionDescriptors ?? []).Select(item => item.Action))
                .Concat((device.LatestConnection?.ActionDescriptors ?? []).Select(item => item.Action));
        return names.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal).Order();
    }

    public static bool IsWatcherInProject(Watcher watcher, string? projectId) =>
        watcher.Engine != "device_rule" && watcher.Observe["kind"]?.ToString() != "device_rule"
        && watcher.ContextScope?.ProjectId == projectId;
}
