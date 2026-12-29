using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed partial class SettingsPageViewModel
{
    private IReadOnlyList<ConnectedDeviceCommandHistoryItem>? _connectedDeviceOverviewCommands;
    private bool _connectedDeviceOverviewCommandsUnavailable;

    public ConnectedDeviceFleetOverviewViewModel ConnectedDevicesOverview => new(
        ConnectedDevices,
        ConnectedDeviceEventRules,
        _latestConnectedDeviceEvents,
        _connectedDeviceOverviewCommands,
        _connectedDeviceOverviewCommandsUnavailable);

    private void UpdateConnectedDeviceOverviewCommands(IReadOnlyList<ConnectedDeviceCommandHistoryItem>? commands)
    {
        _connectedDeviceOverviewCommandsUnavailable = commands is null;
        if (commands is not null)
        {
            _connectedDeviceOverviewCommands = commands;
        }
    }
}

public sealed class ConnectedDeviceFleetOverviewViewModel
{
    public ConnectedDeviceFleetOverviewViewModel(
        IReadOnlyCollection<ConnectedDeviceViewModel> devices,
        IReadOnlyCollection<ConnectedDeviceEventRuleViewModel> rules,
        IReadOnlyDictionary<string, IReadOnlyList<ConnectedDeviceEvent>> deviceEvents,
        IReadOnlyList<ConnectedDeviceCommandHistoryItem>? commands,
        bool commandsUnavailable = false)
    {
        var onlineCount = devices.Count(device => device.IsOnline && !device.IsRevoked);
        var offlineCount = devices.Count(device => !device.IsOnline && !device.IsRevoked);
        var revokedCount = devices.Count(device => device.IsRevoked);
        DeviceSummary = $"{onlineCount} online, {offlineCount} offline";
        if (revokedCount > 0)
        {
            DeviceSummary += $", {revokedCount} revoked";
        }

        var components = devices.SelectMany(device => device.Components).ToArray();
        var attentionCount = components.Count(component => component.Status is "Degraded" or "Offline");
        ComponentSummary = components.Length == 0
            ? "No component health reported"
            : $"{attentionCount} of {components.Length} components need attention";
        ActiveDevices = devices.Where(device => device.IsOnline && !device.IsRevoked)
            .OrderByDescending(device => device.LastSeenSortValue)
            .ThenBy(device => device.Title, StringComparer.CurrentCultureIgnoreCase)
            .Take(3)
            .ToArray();
        ActiveDevicesSummary = onlineCount > ActiveDevices.Count
            ? $"{ActiveDevices.Count} of {onlineCount} online devices, most recently seen"
            : "Online devices";

        var enabledCount = rules.Count(rule => rule.Enabled);
        var errorCount = rules.Count(rule => rule.HasLastError);
        RulesSummary = $"{enabledCount} enabled, {rules.Count - enabledCount} paused";
        RuleHealthSummary = errorCount switch
        {
            0 => "No rule errors reported",
            1 => "1 rule has a reported error",
            _ => $"{errorCount} rules have a reported error"
        };

        RecentEvents = devices.Where(device => !device.IsRevoked)
            .SelectMany(device => deviceEvents.TryGetValue(device.Id, out var events)
                ? events.Select(deviceEvent => (Event: deviceEvent, Device: device.Title))
                : Enumerable.Empty<(ConnectedDeviceEvent Event, string Device)>())
            .OrderByDescending(item => item.Event.OccurredAt)
            .ThenBy(item => item.Event.Id, StringComparer.Ordinal)
            .Take(3)
            .Select(item => new ConnectedDeviceEventViewModel(item.Event, item.Device))
            .ToArray();

        RecentCommands = (commands ?? Array.Empty<ConnectedDeviceCommandHistoryItem>())
            .OrderByDescending(command => command.CreatedAt)
            .ThenBy(command => command.Id, StringComparer.Ordinal)
            .Take(3)
            .Select(command => new ConnectedDeviceCommandHistoryItemViewModel(command))
            .ToArray();
        if (commandsUnavailable)
        {
            if (commands is null)
                CommandSnapshotStatus = "Command history unavailable";
            else
                CommandSnapshotStatus = "Refresh failed. Showing the previous command snapshot.";
        }
        else if (commands is null)
            CommandSnapshotStatus = "Command history not loaded";
        else
            CommandSnapshotStatus = string.Empty;
    }

    public string DeviceSummary { get; }
    public string ComponentSummary { get; }
    public string ActiveDevicesSummary { get; }
    public IReadOnlyList<ConnectedDeviceViewModel> ActiveDevices { get; }
    public bool HasNoActiveDevices => ActiveDevices.Count == 0;
    public string RulesSummary { get; }
    public string RuleHealthSummary { get; }
    public IReadOnlyList<ConnectedDeviceEventViewModel> RecentEvents { get; }
    public bool HasNoRecentEvents => RecentEvents.Count == 0;
    public IReadOnlyList<ConnectedDeviceCommandHistoryItemViewModel> RecentCommands { get; }
    public bool HasNoRecentCommands => RecentCommands.Count == 0 && !HasCommandSnapshotStatus;
    public string CommandSnapshotStatus { get; }
    public bool HasCommandSnapshotStatus => !string.IsNullOrEmpty(CommandSnapshotStatus);
}
