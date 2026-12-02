using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Reflection;
using System.Windows.Input;

namespace GaiaDesktop.Tests;

public sealed class ConnectedDeviceNavigationTests
{
    [Fact]
    public async Task ApplyingAndClearingCommandScopeNotifiesTheDisplayedLabel()
    {
        using var fixture = new Fixture();
        var model = fixture.Model;
        await model.LoadConnectedDevicesAsync();
        var fleetText = model.ConnectedDeviceCommandsScopeText;
        var scopeChanges = 0;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(model.ConnectedDeviceCommandsScopeText)) scopeChanges++;
        };
        model.CommandFilterDevice = model.ConnectedDevices[0];
        await Execute(model.ApplyConnectedDeviceCommandFiltersCommand);
        Assert.Equal(1, scopeChanges);
        Assert.NotEqual(fleetText, model.ConnectedDeviceCommandsScopeText);
        Assert.Equal(model.CommandFilterDevice.Id, fixture.Queries[^1]["deviceId"]);

        await Execute(model.ClearConnectedDeviceCommandFiltersCommand);
        Assert.Equal(2, scopeChanges);
        Assert.Equal(fleetText, model.ConnectedDeviceCommandsScopeText);
        Assert.Null(fixture.Queries[^1]["deviceId"]);
    }

    [Theory]
    [InlineData("events")]
    [InlineData("commands")]
    public async Task InvestigationReplacesCachedHistoryAndScopesPagination(string tab)
    {
        using var fixture = new Fixture();
        await fixture.Model.LoadConnectedDevicesAsync();
        await Execute(fixture.Model.SelectConnectedDevicesFleetTabCommand, tab);
        Assert.Null(fixture.Queries[^1]["deviceId"]);

        foreach (var id in new[] { "device-a", "device-b" })
        {
            var before = fixture.Queries.Count;
            await fixture.Model.InvestigateDeviceAsync(id, tab);
            Assert.Equal(before + 1, fixture.Queries.Count);
            Assert.Equal(id, fixture.Queries[^1]["deviceId"]);
            Assert.Equal(0, fixture.Queries[^1]["offset"]);
            Assert.Equal(50, tab == "events" ? fixture.Model.ConnectedDeviceFleetEvents.Count : fixture.Model.ConnectedDeviceCommands.Count);

            await fixture.LoadMore(tab);
            Assert.Equal(id, fixture.Queries[^1]["deviceId"]);
            Assert.Equal(50, fixture.Queries[^1]["offset"]);
        }
    }

    [Theory]
    [InlineData("events")]
    [InlineData("commands")]
    public async Task BackRestoresFiltersAndReloadsTheirFirstPage(string tab)
    {
        using var fixture = new Fixture();
        var model = fixture.Model;
        await model.LoadConnectedDevicesAsync();
        model.EventFilterType = "sensor.motion";
        model.EventFilterSeverity = "warning";
        model.EventFilterHasMedia = true;
        model.CommandFilterStatus = "failed";
        model.CommandFilterAction = "capture";
        model.CommandFilterRuntime = "local_agent";
        var range = tab == "events" ? model.EventHistoryRange : model.CommandHistoryRange;
        range.FromDate = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        range.FromTime = TimeSpan.FromHours(9);
        range.UseFrom = true;
        await Execute(model.SelectConnectedDevicesFleetTabCommand, tab);
        model.EventFilterDevice = model.ConnectedDevices.Single(device => device.Id == "device-a");
        model.CommandFilterDevice = model.EventFilterDevice;
        await Execute(tab == "events" ? model.ApplyConnectedDeviceEventFiltersCommand : model.ApplyConnectedDeviceCommandFiltersCommand);
        var expected = fixture.Queries[^1];
        Assert.Equal("device-a", expected["deviceId"]);
        await fixture.LoadMore(tab);

        await model.InvestigateDeviceAsync("device-b", "devices");
        model.EventFilterType = "changed";
        model.CommandFilterAction = "changed";
        range.Clear();
        var before = fixture.Queries.Count;
        await model.ReturnToDeviceViewCommand.ExecuteAsync(null);

        Assert.Equal(tab, model.SelectedConnectedDevicesFleetTab);
        Assert.Equal(before + 1, fixture.Queries.Count);
        foreach (var (key, value) in expected)
            Assert.Equal(value, fixture.Queries[^1][key]);

        await fixture.LoadMore(tab);
        Assert.Equal(50, fixture.Queries[^1]["offset"]);
        foreach (var (key, value) in expected.Where(pair => pair.Key != "offset"))
            Assert.Equal(value, fixture.Queries[^1][key]);
    }

    private static Task Execute(ICommand command, object? parameter = null) =>
        ((IAsyncRelayCommand)command).ExecuteAsync(parameter);

    private sealed class Fixture : IDisposable
    {
        public SettingsPageViewModel Model { get; }
        public List<Dictionary<string, object?>> Queries { get; } = [];

        public Fixture()
        {
            var constructor = typeof(SettingsPageViewModel).GetConstructors().MaxBy(item => item.GetParameters().Length)!;
            Model = (SettingsPageViewModel)constructor.Invoke(constructor.GetParameters().Select(parameter =>
            {
                var stub = DispatchProxy.Create(parameter.ParameterType, typeof(ChatImageDraftSettingsTests.InterfaceStub));
                ((ChatImageDraftSettingsTests.InterfaceStub)stub).Handler = Handle;
                return stub;
            }).ToArray());
        }

        public Task LoadMore(string tab) => Execute(tab == "events"
            ? Model.LoadMoreConnectedDeviceFleetEventsCommand : Model.LoadMoreConnectedDeviceCommandsCommand);

        private object? Handle(MethodInfo method, object?[]? args)
        {
            if (method.Name == "RunOnUIThreadAsync")
            {
                ((Action)args![0]!)();
                return Task.CompletedTask;
            }

            if (method.Name == "ListDevicesAsync")
                return Task.FromResult<IReadOnlyList<ConnectedDevice>>([
                    new() { Id = "device-a", Label = "A", Status = "online" },
                    new() { Id = "device-b", Label = "B", Status = "online" }]);

            if (method.Name == "ListEventsAsync")
                return Task.FromResult<IReadOnlyList<ConnectedDeviceEvent>>([]);

            if (method.Name == "ListEventRulesAsync")
                return Task.FromResult<IReadOnlyList<ConnectedDeviceEventRule>>([]);

            if (method.Name is "ListFleetEventsAsync" or "ListCommandsAsync")
            {
                var query = method.GetParameters().Select((parameter, index) => (parameter.Name!, args![index]))
                    .ToDictionary(pair => pair.Item1, pair => pair.Item2);
                if (!query.ContainsKey("fromTime"))
                    return Task.FromResult<IReadOnlyList<ConnectedDeviceCommandHistoryItem>>([]);

                Queries.Add(query);
                var deviceId = (string?)query["deviceId"] ?? "fleet";
                var offset = (int)query["offset"]!;
                var count = (int)query["limit"]!;
                if (method.Name == "ListFleetEventsAsync")
                    return Task.FromResult<IReadOnlyList<ConnectedDeviceEvent>>(Enumerable.Range(offset, count)
                        .Select(index => new ConnectedDeviceEvent { Id = $"{deviceId}-{index}", DeviceId = deviceId, EventType = "sensor.motion" }).ToList());

                return Task.FromResult<IReadOnlyList<ConnectedDeviceCommandHistoryItem>>(Enumerable.Range(offset, count)
                    .Select(index => new ConnectedDeviceCommandHistoryItem { Id = $"{deviceId}-{index}", DeviceId = deviceId, Action = "capture" }).ToList());
            }

            return ChatImageDraftSettingsTests.InterfaceStub.Empty(method.ReturnType);
        }

        public void Dispose() => Model.Dispose();
    }
}
