using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed class ConnectedDeviceOverviewTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] ExpectedDevices = ["device-4", "device-3", "device-2"];
    private static readonly string[] ExpectedEvents = ["new", "middle", "older"];
    private static readonly string[] ExpectedCommands = ["command-4", "command-3", "command-2"];

    [Fact]
    public void SummarizesHealthAndRulesWithoutCountingRevokedDevicesAsOffline()
    {
        ConnectedDeviceViewModel[] devices =
        [
            new(new() { Id = "online", Status = "online", Components = [new() { Id = "camera", Status = "degraded" }, new() { Id = "sensor", Status = "offline" }, new() { Id = "motor", Status = "online" }] }),
            new(new() { Id = "offline", Status = "offline" }),
            new(new() { Id = "revoked", Status = "revoked" }),
        ];
        ConnectedDeviceEventRuleViewModel[] rules =
        [
            new(new() { Enabled = true }, []),
            new(new() { Enabled = false, LastError = "Action failed" }, []),
        ];

        var overview = new ConnectedDeviceFleetOverviewViewModel(devices, rules, EmptyEvents(), []);

        Assert.Equal("1 online, 1 offline, 1 revoked", overview.DeviceSummary);
        Assert.Equal("2 of 3 components need attention", overview.ComponentSummary);
        Assert.Equal("1 enabled, 1 paused", overview.RulesSummary);
        Assert.Equal("1 rule has a reported error", overview.RuleHealthSummary);
        Assert.Equal("online", Assert.Single(overview.ActiveDevices).Id);
    }

    [Fact]
    public void OnlinePreviewIsBoundedAndSortedByLastSeenWithoutMutatingFleet()
    {
        var devices = Enumerable.Range(0, 5)
            .Select(index => new ConnectedDeviceViewModel(new() { Id = $"device-{index}", Status = "online", LastSeenAt = Now.AddMinutes(index) }))
            .ToArray();

        var overview = new ConnectedDeviceFleetOverviewViewModel(devices, [], EmptyEvents(), []);

        Assert.Equal(ExpectedDevices, overview.ActiveDevices.Select(device => device.Id));
        Assert.Equal("3 of 5 online devices, most recently seen", overview.ActiveDevicesSummary);
        Assert.Equal("device-0", devices[0].Id);
    }

    [Fact]
    public void RecentEventsAreMergedChronologicallyFromVisibleNonRevokedDevices()
    {
        ConnectedDeviceViewModel[] devices =
        [
            new(new() { Id = "a", Label = "Workbench", Status = "online" }),
            new(new() { Id = "b", Label = "Office", Status = "offline" }),
            new(new() { Id = "revoked", Status = "revoked" }),
        ];
        var events = new Dictionary<string, IReadOnlyList<ConnectedDeviceEvent>>
        {
            ["a"] = [Event("old", -4), Event("new", -1)],
            ["b"] = [Event("middle", -2), Event("older", -3)],
            ["revoked"] = [Event("revoked-event", 0)],
            ["hidden"] = [Event("hidden-event", 1)],
        };

        var overview = new ConnectedDeviceFleetOverviewViewModel(devices, [], events, []);

        Assert.Equal(ExpectedEvents, overview.RecentEvents.Select(item => item.Id));
        Assert.Equal("Workbench", overview.RecentEvents[0].Label);
        Assert.Equal("Office", overview.RecentEvents[1].Label);
        Assert.False(overview.HasNoRecentEvents);
    }

    [Fact]
    public void CommandPreviewPreservesFleetScopeAndOrdersTheSnapshot()
    {
        var commands = Enumerable.Range(0, 5)
            .Select(index => new ConnectedDeviceCommandHistoryItem { Id = $"command-{index}", DeviceId = "another-device", Action = "capture", Status = "completed", CreatedAt = Now.AddMinutes(index) })
            .ToArray();

        var overview = new ConnectedDeviceFleetOverviewViewModel([], [], EmptyEvents(), commands, commandsUnavailable: true);

        Assert.Equal(ExpectedCommands, overview.RecentCommands.Select(command => command.Id));
        Assert.Equal("another-device", overview.RecentCommands[0].DeviceText);
        Assert.Equal("command-0", commands[0].Id);
        Assert.Contains("previous command snapshot", overview.CommandSnapshotStatus);
        Assert.True(overview.HasCommandSnapshotStatus);
        Assert.False(overview.HasNoRecentCommands);
    }

    [Theory]
    [InlineData(false, "Command history not loaded")]
    [InlineData(true, "Command history unavailable")]
    public void MissingCommandSnapshotIsNotPresentedAsEmptyHistory(bool unavailable, string expected)
    {
        var overview = new ConnectedDeviceFleetOverviewViewModel([], [], EmptyEvents(), null, unavailable);

        Assert.Equal(expected, overview.CommandSnapshotStatus);
        Assert.True(overview.HasCommandSnapshotStatus);
        Assert.False(overview.HasNoRecentCommands);
    }

    [Fact]
    public void EmptyLoadedSnapshotHasExplicitEmptyStates()
    {
        var overview = new ConnectedDeviceFleetOverviewViewModel([], [], EmptyEvents(), []);

        Assert.Equal("0 online, 0 offline", overview.DeviceSummary);
        Assert.Equal("No component health reported", overview.ComponentSummary);
        Assert.Equal("0 enabled, 0 paused", overview.RulesSummary);
        Assert.True(overview.HasNoActiveDevices);
        Assert.True(overview.HasNoRecentEvents);
        Assert.True(overview.HasNoRecentCommands);
        Assert.False(overview.HasCommandSnapshotStatus);
    }

    private static Dictionary<string, IReadOnlyList<ConnectedDeviceEvent>> EmptyEvents() => new();

    private static ConnectedDeviceEvent Event(string id, int minutes) => new()
    {
        Id = id,
        EventType = "sensor.observed",
        OccurredAt = Now.AddMinutes(minutes),
    };
}
