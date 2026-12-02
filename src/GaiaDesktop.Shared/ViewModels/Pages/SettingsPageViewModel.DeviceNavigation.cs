using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;

namespace GaiaDesktop.Shared.ViewModels.Pages;

public sealed partial class SettingsPageViewModel
{
    private sealed record DeviceNavigationState(string Tab, string Search, string Status, bool Attention,
        ConnectedDeviceViewModel? EventDevice, string EventType, string Severity, bool HasMedia,
        ConnectedDeviceViewModel? CommandDevice, string CommandStatus, string Action, string Runtime, string Sort, bool ShowRevoked,
        ConnectedDeviceHistoryRange.Snapshot EventRange, ConnectedDeviceHistoryRange.Snapshot CommandRange);
    public sealed record DeviceFilterOption(string Key, string Label);
    public IReadOnlyList<DeviceFilterOption> EventSeveritiesOptions => EventSeverities.Select(value => new DeviceFilterOption(value, value == "all" ? "Any severity" : System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(value))).ToArray();
    public IReadOnlyList<DeviceFilterOption> CommandStatusesOptions => CommandStatuses.Select(value => new DeviceFilterOption(value, value switch { "all" => "Any status", "attention" => "Needs attention", _ => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(value) })).ToArray();
    public IReadOnlyList<DeviceFilterOption> CommandRuntimesOptions => CommandRuntimes.Select(value => new DeviceFilterOption(value, value switch { "all" => "Any runtime", "local_agent" => "Local agent", "embedded_http" => "Embedded HTTP", _ => value })).ToArray();
    private readonly Stack<DeviceNavigationState> _deviceNavigation = new();
    public bool CanReturnToDeviceView => _deviceNavigation.Count > 0;
    public string ReturnToDeviceViewText => _deviceNavigation.TryPeek(out var previous) ? $"Back to {previous.Tab}" : "Back";

    public async Task InvestigateDeviceAsync(string? deviceId, string tab)
    {
        var model = _latestConnectedDevices.FirstOrDefault(device => device.Id == deviceId);
        if (model == null) { ConnectedDevicesStatusText = "This device is no longer available. Refresh the fleet."; return; }
        var device = ConnectedDevices.FirstOrDefault(device => device.Id == deviceId) ?? new ConnectedDeviceViewModel(model);
        _deviceNavigation.Push(new(SelectedConnectedDevicesFleetTab, DeviceBrowser.Search, DeviceBrowser.Status, DeviceBrowser.AttentionOnly,
            EventFilterDevice, EventFilterType, EventFilterSeverity, EventFilterHasMedia,
            CommandFilterDevice, CommandFilterStatus, CommandFilterAction, CommandFilterRuntime, DeviceBrowser.Sort, ShowRevokedConnectedDevices,
            EventHistoryRange.Capture(), CommandHistoryRange.Capture()));
        NotifyDeviceNavigation();
        if (tab == "devices")
        {
            if (device.IsRevoked) ShowRevokedConnectedDevices = true;
            DeviceBrowser.Search = device.Id;
            DeviceBrowser.Status = "Any status";
            DeviceBrowser.AttentionOnly = false;
            foreach (var row in DeviceBrowser.VisibleDevices) row.DetailsExpanded = true;
        }
        else if (tab == "events") EventFilterDevice = device;
        else if (tab == "commands") { CommandFilterDevice = device; _selectedConnectedDeviceCommandsDevice = device; }
        OnPropertyChanged(nameof(ConnectedDeviceCommandsScopeText));
        await SelectConnectedDevicesFleetTabAsync(tab);
    }

    [RelayCommand]
    private async Task ReturnToDeviceViewAsync()
    {
        if (!_deviceNavigation.TryPop(out var previous)) return;
        ShowRevokedConnectedDevices = previous.ShowRevoked;
        DeviceBrowser.Sort = previous.Sort;
        EventHistoryRange.Restore(previous.EventRange);
        CommandHistoryRange.Restore(previous.CommandRange);
        DeviceBrowser.Search = previous.Search;
        DeviceBrowser.Status = previous.Status;
        DeviceBrowser.AttentionOnly = previous.Attention;
        EventFilterDevice = previous.EventDevice;
        EventFilterType = previous.EventType;
        EventFilterSeverity = previous.Severity;
        EventFilterHasMedia = previous.HasMedia;
        CommandFilterDevice = previous.CommandDevice;
        _selectedConnectedDeviceCommandsDevice = previous.CommandDevice;
        CommandFilterStatus = previous.CommandStatus;
        CommandFilterAction = previous.Action;
        CommandFilterRuntime = previous.Runtime;
        NotifyDeviceNavigation();
        OnPropertyChanged(nameof(ConnectedDeviceCommandsScopeText));
        await SelectConnectedDevicesFleetTabAsync(previous.Tab);
    }

    private void NotifyDeviceNavigation()
    {
        OnPropertyChanged(nameof(CanReturnToDeviceView));
        OnPropertyChanged(nameof(ReturnToDeviceViewText));
    }
}
