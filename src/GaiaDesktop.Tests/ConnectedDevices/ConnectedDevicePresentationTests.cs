using Gaia.Sdk.ConnectedDevices;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;
using System.Globalization;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class ConnectedDevicePresentationTests
{
    [Theory]
    [InlineData("offline")]
    [InlineData("revoked")]
    public void OfflineParentOverridesStaleComponentAndActionAvailability(string status)
    {
        var device = Device(status);
        var view = new ConnectedDeviceViewModel(device);
        Assert.Equal("Offline", Assert.Single(view.Components).Status);
        Assert.Equal(status == "revoked" ? 0 : 1, view.DegradedComponentCount);
        var action = Assert.Single(Assert.Single(view.CapabilityGroups).Actions);
        Assert.False(action.IsAvailable);
        Assert.Equal("Parent device offline", action.StatusText);
        Assert.Equal("online", device.Components![0].Status);
        Assert.Equal("available", device.ActionAvailability![0].Status);
    }

    [Fact]
    public void OnlineParentRetainsReportedAvailabilityAndComponentStatus()
    {
        var view = new ConnectedDeviceViewModel(Device("online"));
        Assert.Equal("Online", Assert.Single(view.Components).Status);
        Assert.True(Assert.Single(Assert.Single(view.CapabilityGroups).Actions).IsAvailable);
    }

    [Theory]
    [InlineData("disconnected", "/default", "Capture")]
    [InlineData("connected", "/active", "Active capture")]
    public void OnlyActiveConnectionOverridesDeviceDefaults(string status, string directory, string actionLabel)
    {
        var device = Device("online");
        device.DefaultWorkingDirectory = "/default";
        device.LatestConnection = new() { Status = status, WorkingDirectory = "/active", ActionDescriptors = [Action("Active capture")] };
        var view = new ConnectedDeviceViewModel(device);
        Assert.Equal(directory, view.WorkingDirectory);
        Assert.Equal(actionLabel, Assert.Single(Assert.Single(view.CapabilityGroups).Actions).Label);
    }

    [Fact]
    public void EventOnlyDevicesExposeDeliveryPoliciesAndRawFallback()
    {
        var device = JsonSerializer.Deserialize<ConnectedDevice>("""
            {"id":"sensor","status":"offline","eventDescriptors":[{"event":"motion","capability":"motion","capabilityLabel":"Motion","label":"Motion detected","delivery":{"mode":"durable_event","maximumAgeMs":120000}}]}
            """, GaiaJson.Options)!;
        var view = new ConnectedDeviceViewModel(device);
        var descriptor = Assert.Single(Assert.Single(view.CapabilityGroups).Actions);
        Assert.True(descriptor.IsEvent);
        Assert.Equal("Durable · 2 min", descriptor.DeliveryText);
        Assert.True(descriptor.IsAvailable);
        device.EventDescriptors = null;
        device.SupportedEvents = ["custom.event"];
        view = new(device);
        Assert.True(view.HasCapabilities);
        Assert.True(view.HasRawCapabilities);
        Assert.Equal("custom.event", Assert.Single(view.RawCapabilities));
    }

    [Fact]
    public void BrowserFiltersSearchesAndSortsWithoutChangingFleetTotals()
    {
        var browser = new ConnectedDeviceBrowserViewModel();
        ConnectedDeviceViewModel[] devices = [new(Device("online", "Zulu")), new(Device("offline", "Alpha"))];
        browser.SetDevices(devices);
        browser.AttentionOnly = true;
        Assert.Equal("Alpha", Assert.Single(browser.VisibleDevices).Title);
        browser.Status = "Online";
        Assert.True(browser.HasNoResults);
        browser.ClearFiltersCommand.Execute(null);
        browser.Search = "camera";
        Assert.Equal(2, browser.VisibleDevices.Count);
        browser.Sort = "Name (A–Z)";
        Assert.Equal("Alpha", browser.VisibleDevices[0].Title);
        Assert.Equal("Zulu", devices[0].Title);
        Assert.Equal(2, devices.Length);
    }

    [Fact]
    public void DeviceDetailsStayExpandedAcrossRefreshAndFilters()
    {
        var browser = new ConnectedDeviceBrowserViewModel();
        browser.SetDevices([new(Device("online", "A")), new(Device("online", "B"))]);
        browser.Search = "A";
        browser.Status = "Online";
        browser.VisibleDevices[0].DetailsExpanded = true;
        browser.SetDevices([new(Device("online", "A")), new(Device("online", "B"))]);
        Assert.True(browser.VisibleDevices[0].DetailsExpanded);
        browser.Search = "";
        Assert.False(browser.VisibleDevices[1].DetailsExpanded);
    }

    [Fact]
    public void RuleSummaryIncludesDisabledEffectsTargetsAndSafeguards()
    {
        var rule = new ConnectedDeviceEventRule { DeviceId = "A", EventType = "motion", Condition = new() { Operator = "number_greater_than", Path = "temperature", Value = 30 }, CooldownSeconds = 60, Effects = [new() { Type = "invoke_device_action", Action = "capture", Enabled = false, DelaySeconds = 5 }] };
        var view = new ConnectedDeviceEventRuleViewModel(rule, [Device("online", "A")]);
        Assert.Contains("Capture on A after 5s (disabled)", view.Summary);
        Assert.Equal("temperature is greater than 30", view.ConditionSummary);
        Assert.Contains(view.Safeguards, field => field.Label == "Cooldown" && field.Value == "60s");
    }

    [Fact]
    public void HistoryRangeRejectsReversedAndEqualBoundsAndSupportsOpenRanges()
    {
        var range = new ConnectedDeviceHistoryRange { UseFrom = true, UseTo = true, FromDate = new(2026, 10, 17, 0, 0, 0, TimeSpan.Zero), ToDate = new(2026, 10, 17, 0, 0, 0, TimeSpan.Zero), FromTime = TimeSpan.FromHours(12), ToTime = TimeSpan.FromHours(11) };
        Assert.False(range.IsValid);
        range.ToTime = range.FromTime;
        Assert.False(range.IsValid);
        range.ToTime = TimeSpan.FromHours(13);
        Assert.True(range.IsValid);
        Assert.Equal(TimeSpan.FromHours(1), range.To - range.From);
        range.Clear();
        Assert.True(range.IsValid);
        Assert.Null(range.From);
        Assert.Null(range.To);
    }

    [Fact]
    public void HistoryRangeCanRestoreOriginalBoundsAfterAnInvestigation()
    {
        var range = new ConnectedDeviceHistoryRange { UseFrom = true, FromTime = TimeSpan.FromHours(9) };
        var original = range.Capture();
        var expected = range.From;
        range.Clear();
        range.Restore(original);
        Assert.Equal(expected, range.From);
        Assert.Null(range.To);
    }

    [Fact]
    public void CommandOutcomeDoesNotHideEitherResultOrError()
    {
        var item = JsonSerializer.Deserialize<ConnectedDeviceCommandHistoryItem>("""
            {"id":"command","status":"canceled","outcomeCertainty":"unknown","resultSummary":"Partial response","errorSummary":"Connection lost"}
            """, GaiaJson.Options)!;
        var view = new ConnectedDeviceCommandHistoryItemViewModel(item);
        Assert.Equal("Unknown", view.OutcomeText);
        Assert.Equal("Partial response", view.ResultText);
        Assert.Equal("Connection lost", view.ErrorText);
        Assert.True(view.IsFailed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HistoryRequestsEncodeTimeRangeAndPagination(bool events)
    {
        using var handler = new HistoryHandler();
        using var http = new HttpClient(handler);
        var client = new ConnectedDevicesClient(http, new Endpoint(), new Token(), new Refresh());
        var start = new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.FromHours(-4));
        if (events) await client.ListFleetEventsAsync(deviceId: "a/b", offset: 50, fromTime: start, beforeTime: start.AddHours(1));
        else await client.ListCommandsAsync(deviceId: "a/b", status: "attention", offset: 50, fromTime: start, beforeTime: start.AddHours(1));
        Assert.Contains("deviceId=a%2Fb", handler.Query, StringComparison.Ordinal);
        Assert.Contains("offset=50", handler.Query, StringComparison.Ordinal);
        var decoded = Uri.UnescapeDataString(handler.Query);
        Assert.Contains("from=" + start.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture), decoded, StringComparison.Ordinal);
        Assert.Contains("to=" + start.AddHours(1).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture), decoded, StringComparison.Ordinal);
    }

    private static DeviceActionDescriptor Action(string label) => new() { Action = "capture", Capability = "camera", CapabilityLabel = "Camera", Label = label, Kind = "actuator" };
    private static ConnectedDevice Device(string status, string name = "Pi") => new()
    {
        Id = name, Label = name, Status = status, Components = [new() { Id = "camera", Status = "online" }],
        ActionDescriptors = [Action("Capture")], ActionAvailability = [new() { Action = "capture", Status = "available" }],
    };
    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test"; }
    private sealed class Token : IGaiaTokenProvider { public string? GetAccessToken() => "token"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler
    {
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
    private sealed class HistoryHandler : HttpMessageHandler
    {
        public string Query { get; private set; } = string.Empty;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Query = request.RequestUri!.Query;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"events\":[],\"commands\":[]}") });
        }
    }
}
