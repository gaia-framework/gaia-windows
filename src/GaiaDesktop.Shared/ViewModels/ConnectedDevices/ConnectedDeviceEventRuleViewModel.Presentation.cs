using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.ConnectedDevices;

public sealed partial class ConnectedDeviceEventRuleViewModel
{
    public string Summary => $"When {EventLabel} on {DeviceText} → {(_rule.Effects.Count == 0 ? "no effects configured" : string.Join("; ", _rule.Effects.Select(DescribeEffect)))}";
    private string EventLabel => _devices.FirstOrDefault(device => device.Id == _rule.DeviceId)?.EventDescriptors?.FirstOrDefault(descriptor => descriptor.Event == EventType)?.Label ?? EventType;
    public IReadOnlyList<ConnectedDeviceField> Safeguards =>
    [
        new("Condition", ConditionSummary), new("Cooldown", $"{_rule.CooldownSeconds}s"),
        new("Failure backoff", $"{_rule.FailureBackoffSeconds}s"), new("Hourly attempt limit", $"{_rule.HourlyAttemptLimit}"),
    ];
    public string ConditionSummary => _rule.Condition is not { } condition ? "Every matching event" : condition.Operator switch
    {
        "time_window" => $"Between {condition.Start} and {condition.End} ({condition.Timezone ?? "UTC"})",
        "payload_equals" => $"{condition.Path} equals {JsonSerializer.Serialize(condition.Value)}",
        "number_greater_than" => $"{condition.Path} is greater than {JsonSerializer.Serialize(condition.Value)}",
        "number_less_than" => $"{condition.Path} is less than {JsonSerializer.Serialize(condition.Value)}",
        _ => condition.Operator,
    };

    private string DescribeEffect(ConnectedDeviceEventRuleEffect effect)
    {
        var targetId = effect.Target?.Kind == "device" ? effect.Target.DeviceId : _rule.DeviceId;
        var target = _devices.FirstOrDefault(device => device.Id == targetId);
        var targetName = target?.Label ?? target?.DeviceName ?? targetId ?? "the triggering device";
        var description = effect.Type switch
        {
            "notify" => "notify you", "post_message" => "post a message", "run_ai" => "run GAIA",
            "invoke_device_action" => $"{target?.ActionDescriptors?.FirstOrDefault(descriptor => descriptor.Action == effect.Action)?.Label ?? effect.Action} on {targetName}",
            "realtime_media" => $"{CameraOperation(effect.Operation)} on {targetName}",
            _ => effect.Type,
        };
        if (effect.DelaySeconds is > 0) description += $" after {effect.DelaySeconds}s";
        if (!effect.Enabled) description += " (disabled)";
        return description;
    }

    private static string CameraOperation(string? operation) => operation switch
    {
        "start_stream" => "start streaming", "start_recording" => "start recording", "analyze_stream" => "analyze the camera", _ => operation ?? "camera action",
    };
}
