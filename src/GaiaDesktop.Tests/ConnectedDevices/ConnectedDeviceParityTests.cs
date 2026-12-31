using Gaia.Sdk.ConnectedDevices;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using Gaia.Sdk.Contracts.Models.RealtimeMedia;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;
using GaiaDesktop.Shared.ViewModels.Pages;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class ConnectedDeviceParityTests
{
    private static readonly int[] PayloadArray = [1, 2];
    private static readonly string[] MediaArray = ["a", "b"];
    private static readonly ConnectedDevice[] Fleet =
    [
        new() { Id = "pi", Status = "offline", RealtimeMediaSources = [new() { SourceId = "camera", PublisherModes = ["whip"], Profiles = [new() { Id = "720p15" }] }] },
        new() { Id = "other", Status = "online", RealtimeMediaSources = [new() { SourceId = "other-camera", PublisherModes = ["whip"], Profiles = [new() { Id = "1080p" }] }] },
    ];

    private static ConnectedDeviceRuleEffectFormViewModel Camera(string operation = "analyze_stream") => new()
    {
        Type = "realtime_media", Operation = operation, SourceId = "camera", ProfileId = "720p15", Prompt = "Describe activity.",
    };

    [Theory]
    [InlineData("start_stream")]
    [InlineData("start_recording")]
    [InlineData("analyze_stream")]
    public void CameraRoundTripKeepsIdentityTargetBoundsAndUnknownFields(string operation)
    {
        var model = Camera(operation).BuildEffect(Fleet, "pi");
        model.AdditionalProperties = new() { ["futureSetting"] = JsonSerializer.SerializeToElement(new { enabled = false }) };
        model.Required = false;
        model.DelaySeconds = 12;
        var form = ConnectedDeviceRuleEffectFormViewModel.FromModel(model, Fleet.Select(device => new ConnectedDeviceViewModel(device)));
        var saved = form.BuildEffect(Fleet, "pi");
        Assert.Equal(model.Id, saved.Id);
        Assert.Equal(operation, saved.Operation);
        Assert.Equal("event_device", saved.Target?.Kind);
        Assert.Equal(300, saved.MaximumSeconds);
        Assert.False(saved.Required);
        Assert.Equal(12, saved.DelaySeconds);
        Assert.False(saved.AdditionalProperties!["futureSetting"].GetProperty("enabled").GetBoolean());
        Assert.Equal(operation == "analyze_stream" ? 1 : null, saved.FrameCount);
        Assert.Equal(operation == "analyze_stream" ? false : null, saved.RetainEvidence);
    }

    [Theory]
    [InlineData(29)]
    [InlineData(1801)]
    public void RejectsCameraDurationOutsideBackendBounds(int duration)
    {
        var form = Camera(); form.MaximumSeconds = duration;
        Assert.Throws<InvalidOperationException>(() => form.BuildEffect(Fleet, "pi"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void RejectsCameraFrameCountOutsideBackendBounds(int frames)
    {
        var form = Camera(); form.FrameCount = frames;
        Assert.Throws<InvalidOperationException>(() => form.BuildEffect(Fleet, "pi"));
    }

    [Fact]
    public void RejectsUnsupportedAndCrossDeviceProfilesWithoutMutatingOriginal()
    {
        var form = Camera(); form.ProfileId = "1080p";
        Assert.Throws<InvalidOperationException>(() => form.BuildEffect(Fleet, "pi"));
        form.ProfileId = "720p15";
        Assert.Throws<InvalidOperationException>(() => form.BuildEffect(Fleet, "other"));
        form.TargetKind = "device"; form.OriginalTargetDeviceId = "missing";
        Assert.Throws<InvalidOperationException>(() => form.BuildEffect(Fleet, null));
        Assert.Equal("missing", form.OriginalTargetDeviceId);
    }

    [Fact]
    public void NonWhipSourcesAndRevokedDevicesAreNotCameraTargets()
    {
        var devices = new[] { new ConnectedDevice { Id = "pi", Status = "revoked", RealtimeMediaSources = Fleet[0].RealtimeMediaSources } };
        Assert.Throws<InvalidOperationException>(() => Camera().BuildEffect(devices, "pi"));
        devices[0].Status = "online";
        devices[0].RealtimeMediaSources = [new() { SourceId = "camera", PublisherModes = ["rtsp"], Profiles = [new() { Id = "720p15" }] }];
        Assert.Throws<InvalidOperationException>(() => Camera().BuildEffect(devices, "pi"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8001)]
    public void AnalysisPromptHasBoundedLength(int length)
    {
        var form = Camera(); form.Prompt = new string('x', length);
        Assert.Throws<InvalidOperationException>(() => form.BuildEffect(Fleet, "pi"));
    }

    [Theory]
    [InlineData("notify")]
    [InlineData("post_message")]
    [InlineData("run_ai")]
    public void MessageEffectsPreserveDeliveryAndFalseNotificationFlags(string type)
    {
        var model = new ConnectedDeviceEventRuleEffect { Id = "effect", Type = type, Delivery = "origin_conversation", Notify = false, NotifyOnCompletion = false, IncludeEventMedia = false, Instructions = "Check the event" };
        var form = ConnectedDeviceRuleEffectFormViewModel.FromModel(model, []);
        var saved = form.BuildEffect(Fleet, null);
        Assert.Equal("origin_conversation", saved.Delivery);
        if (type == "post_message") Assert.False(saved.Notify);
        if (type == "run_ai") Assert.False(saved.NotifyOnCompletion);
    }

    [Fact]
    public void UnknownEffectsAreExplicitlyBlockedInsteadOfRewritten()
    {
        var form = ConnectedDeviceRuleEffectFormViewModel.FromModel(new() { Id = "future", Type = "future_effect" }, []);
        Assert.Throws<InvalidOperationException>(() => form.BuildEffect(Fleet, null));
        Assert.Equal("future_effect", form.Type);
    }

    [Fact]
    public void CustomPayloadSurvivesWithoutDescriptorsButChangingActionClearsIt()
    {
        var original = JsonSerializer.SerializeToElement(new { gain = 0.7, extension = new { value = false } });
        var form = ConnectedDeviceRuleEffectFormViewModel.FromModel(new() { Type = "invoke_device_action", Action = "custom", Payload = original }, []);
        Assert.Equal(original.GetRawText(), form.BuildPayload()!.Value.GetRawText());
        form.Action = "other";
        Assert.Null(form.BuildPayload());
    }

    [Fact]
    public void KnownPayloadFieldsCanBeRemovedWithoutDroppingUnknownFields()
    {
        var form = ConnectedDeviceRuleEffectFormViewModel.FromModel(new() { Type = "invoke_device_action", Action = "set", Payload = JsonSerializer.SerializeToElement(new { value = 5, future = new { array = PayloadArray } }) }, []);
        form.Parameters.Add(new(new() { Name = "value", Label = "Value", Type = "integer" }) { Value = "" });
        var result = form.BuildPayload()!.Value;
        Assert.False(result.TryGetProperty("value", out _));
        Assert.Equal(2, result.GetProperty("future").GetProperty("array").GetArrayLength());
    }

    [Theory]
    [InlineData("  ", "Limit is required.")]
    [InlineData("NaN", "Limit needs a valid number.")]
    [InlineData("Infinity", "Limit needs a valid number.")]
    [InlineData("-0.5", "Limit must be at least 0.")]
    [InlineData("10.5", "Limit must be at most 10.")]
    [InlineData("2.5", "Limit needs a whole number.")]
    public void DeviceIntegerErrorsPreserveValidationOrder(string value, string expected)
    {
        var form = new ConnectedDeviceRuleActionParameterFormViewModel(new()
        {
            Name = "limit", Label = "Limit", Type = "integer", Required = true, Min = 0, Max = 10
        }) { Value = value };

        var error = Assert.Throws<InvalidOperationException>(() => form.ToPayloadValue());
        Assert.Equal(expected, error.Message);
    }

    [Fact]
    public void OptionalDeviceNumberDistinguishesBlankAndFractionalValues()
    {
        var form = new ConnectedDeviceRuleActionParameterFormViewModel(new()
        {
            Name = "offset", Label = "Offset", Type = "number"
        }) { Value = "  " };

        Assert.Null(form.ToPayloadValue());
        form.Value = " 1.25e-1 ";
        Assert.Equal(0.125, Assert.IsType<double>(form.ToPayloadValue()));
    }

    [Fact]
    public void AdvancedAndEnumParameterValuesLoadFromSavedPayload()
    {
        var advanced = new ConnectedDeviceRuleActionParameterFormViewModel(new() { Name = "limit", Label = "Limit", Type = "integer", Advanced = true, DefaultValue = 1 });
        advanced.LoadValue(JsonSerializer.SerializeToElement(42));
        Assert.Equal(42, advanced.ToPayloadValue());
        var option = new ConnectedDeviceRuleActionParameterFormViewModel(new() { Name = "mode", Label = "Mode", Type = "enum", Options = [new() { Label = "High", Value = 3 }] });
        option.LoadValue(JsonSerializer.SerializeToElement(3));
        Assert.Equal("High", option.Value);
        Assert.Equal(3, option.ToPayloadValue());
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("1.0000000000000002")]
    [InlineData("2147483648")]
    [InlineData("-2147483649")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void IntegerInputsRejectFractionsNonFiniteAndOutOfRangeValues(string value)
    {
        var form = new ConnectedDeviceRuleActionParameterFormViewModel(new() { Name = "n", Label = "Number", Type = "integer" }) { Value = value };
        Assert.Throws<InvalidOperationException>(() => form.ToPayloadValue());
    }

    [Theory]
    [InlineData("-2147483648", int.MinValue)]
    [InlineData("2147483647", int.MaxValue)]
    [InlineData("1.5e1", 15)]
    public void IntegerInputsPreserveWholeValues(string value, int expected)
    {
        var form = new ConnectedDeviceRuleActionParameterFormViewModel(new() { Name = "n", Label = "Number", Type = "integer" }) { Value = value };
        Assert.Equal(expected, Assert.IsType<int>(form.ToPayloadValue()));
    }

    [Fact]
    public void ConditionsPreserveTypedBooleansNumbersAndUnfamiliarTimeWindows()
    {
        var form = new ConnectedDeviceRuleConditionForm();
        form.Load(new() { Operator = "payload_equals", Path = "motion", Value = JsonSerializer.SerializeToElement(false) });
        Assert.False(Assert.IsType<bool>(form.Build()!.Value));
        form.Load(new() { Operator = "number_greater_than", Path = "celsius", Value = 21.5 });
        Assert.Equal(21.5, form.Build()!.Value);
        var window = new ConnectedDeviceEventRuleCondition { Operator = "time_window", Start = "22:00", End = "05:00", Timezone = "America/New_York", AdditionalProperties = new() { ["future"] = JsonSerializer.SerializeToElement(true) } };
        form.Load(window);
        Assert.True(form.IsPreserved);
        Assert.Same(window, form.Build());
        form.Mode = "none";
        Assert.Null(form.Build());
    }

    [Fact]
    public void FleetMetadataUsesCurrentHealthAndTransportContracts()
    {
        var device = JsonSerializer.Deserialize<ConnectedDevice>("""
        {"id":"pi","status":"online","transport":"mqtt","mqttProvider":"azure_event_grid","components":[{"id":"camera","status":"degraded"}],"health":{"artifactPendingCount":2,"artifactPendingBytes":4096,"artifactOldestPendingAgeMs":1000},"latestConnection":{"metadata":{"runtime":{"name":"linux","instance":"lab","executionIdentity":"dedicated_user","effectiveUserClass":"non_root","displayBackend":"headless"},"eventDeliveryHealth":{"pendingCount":3,"pendingBytes":2048,"overflowed":true}}}}
        """, GaiaJson.Options)!;
        var viewModel = new ConnectedDeviceViewModel(device);
        Assert.Equal("MQTT 5", viewModel.TransportText);
        Assert.Equal(1, viewModel.DegradedComponentCount);
        Assert.Contains("Pending artifacts: 2", viewModel.ArtifactHealthText);
        Assert.Contains("Overflowed", viewModel.EventDeliveryHealthText);
        Assert.Contains("dedicated_user", viewModel.LinuxRuntimeText);
        Assert.Equal("Azure Event Grid MQTT", viewModel.MqttProviderText);
    }

    [Fact]
    public void EventMediaNavigationUsesOnlyDurableMediaIds()
    {
        var viewModel = new ConnectedDeviceEventViewModel(new() { Payload = JsonSerializer.SerializeToElement(new { mediaId = "a", mediaIds = MediaArray, url = "https://untrusted.invalid" }) }, "Snapshot");
        Assert.Equal(MediaArray, viewModel.MediaIds);
    }

    [Fact]
    public void PairingCancellationIsOnlyAvailableForPendingUnexpiredCodes()
    {
        var enrollment = new ConnectedDeviceEnrollment { Status = "pending", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(1) };
        Assert.True(enrollment.CanRevoke);
        enrollment.Status = "consumed";
        Assert.False(enrollment.CanRevoke);
        enrollment.Status = "pending"; enrollment.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        Assert.False(enrollment.CanRevoke);
    }

    [Fact]
    public async Task PartialRuleUpdatesDistinguishClearedFieldsFromOmittedFields()
    {
        using var handler = new Handler();
        using var http = new HttpClient(handler);
        var auth = new Auth();
        var client = new ConnectedDevicesClient(http, auth, auth, auth);
        await client.UpdateEventRuleAsync("rule", new() { Enabled = false });
        using var pause = JsonDocument.Parse(handler.Body!);
        Assert.False(pause.RootElement.TryGetProperty("deviceId", out _));
        Assert.False(pause.RootElement.TryGetProperty("condition", out _));
        await client.UpdateEventRuleAsync("rule", new() { DeviceId = null, Condition = null });
        using var clear = JsonDocument.Parse(handler.Body!);
        Assert.Equal(JsonValueKind.Null, clear.RootElement.GetProperty("deviceId").ValueKind);
        Assert.Equal(JsonValueKind.Null, clear.RootElement.GetProperty("condition").ValueKind);
        Assert.False(clear.RootElement.TryGetProperty("deviceIdSpecified", out _));
    }

    private sealed class Handler : HttpMessageHandler
    {
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"rule\":{\"id\":\"rule\"}}") };
        }
    }
    private sealed class Auth : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public string ApiBaseUrl => "https://gaia.test";
        public string? GetAccessToken() => "test";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("test");
    }
}
