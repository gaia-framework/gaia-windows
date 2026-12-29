using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using System.Globalization;

namespace GaiaDesktop.Shared.ViewModels.ConnectedDevices;

public sealed record ConnectedDeviceField(string Label, string Value);

public sealed partial class ConnectedDeviceViewModel
{
    private bool _detailsExpanded;
    public bool DetailsExpanded { get => _detailsExpanded; set => SetProperty(ref _detailsExpanded, value); }
    private ConnectedDeviceConnection? ActiveConnection => GetActiveConnection(_device);
    private static ConnectedDeviceConnection? GetActiveConnection(ConnectedDevice device) =>
        device.LatestConnection is { Status: "connected" } connection ? connection : null;

    private static ConnectedDeviceActionAvailability? GetEffectiveAvailability(
        ConnectedDevice device, string action, IReadOnlyDictionary<string, ConnectedDeviceActionAvailability> availability)
    {
        if (device.Status != "online")
        {
            return new() { Action = action, Status = "unavailable", Reason = "Parent device offline" };
        }

        return availability.GetValueOrDefault(action);
    }

    public bool IsPrivileged => _device.LatestConnection?.Metadata?.Runtime?.ExecutionIdentity == "privileged";
    public string RuntimeBadge => _device.LatestConnection?.Metadata?.Runtime is { } runtime ? $"{runtime.Name}:{runtime.Instance}" : string.Empty;
    public bool HasRuntimeBadge => !string.IsNullOrEmpty(RuntimeBadge);
    public string SearchText => string.Join(" ", new[] { Id, Title, _device.DeviceName, _device.DeviceKind, _device.Platform, _device.ClientKind, TransportText }
        .Concat(CapabilityLabels).Concat(RawCapabilities));
    public IReadOnlyList<string> RawCapabilities => (ActiveConnection?.SupportedActions ?? _device.SupportedActions ?? [])
        .Concat(ActiveConnection?.SupportedEvents ?? _device.SupportedEvents ?? []).Distinct().ToArray();
    public bool HasRawCapabilities => !HasCapabilityDetails && RawCapabilities.Count > 0;
    public IReadOnlyList<ConnectedDeviceField> SummaryFields =>
    [
        new("Last seen", LastSeen),
        new("Connections", _device.Health?.ActiveConnectionCount.ToString(CultureInfo.CurrentCulture) ?? "Not reported"),
        new("Hardware components", Components.Count.ToString(CultureInfo.CurrentCulture)),
        new("Event outbox", _device.LatestConnection?.Metadata?.EventDeliveryHealth switch
        {
            null => MissingValueLabel,
            { Overflowed: true } => "Outbox full",
            var health => $"{health.PendingCount} pending"
        }),
    ];

    public IReadOnlyList<ConnectedDeviceField> HealthFields => _device.Health is not { } health ? [] :
    [
        new("Heartbeat", HealthHeartbeat), new("Last event", HealthLastEvent),
        new("Active connections", health.ActiveConnectionCount.ToString(CultureInfo.CurrentCulture)),
        new("Reconnects in 24h", health.RecentReconnectCount.ToString(CultureInfo.CurrentCulture)),
        new("Pending artifacts", health.ArtifactPendingCount.ToString(CultureInfo.CurrentCulture)),
        new("Staged artifact data", FormatBytes(health.ArtifactPendingBytes)),
        new("Oldest artifact", FormatDuration(health.ArtifactOldestPendingAgeMs)),
        new("Last issue", HealthLastIssue),
    ];
    public bool HasEventDeliveryHealth => _device.LatestConnection?.Metadata?.EventDeliveryHealth != null;
    public IReadOnlyList<ConnectedDeviceField> EventDeliveryFields
    {
        get
        {
            if (_device.LatestConnection?.Metadata?.EventDeliveryHealth is not { } health)
                return [];

            return [
                    new("Pending", health.PendingCount.ToString(CultureInfo.CurrentCulture)),
                    new("Queued data", FormatBytes(health.PendingBytes)),
                    new("Oldest pending", FormatDuration(health.OldestPendingAgeMs)),
                    new("Status", health.Overflowed ? "Outbox full" : "Healthy"),
                ];
        }
    }
    public IReadOnlyList<ConnectedDeviceField> AccessFields
    {
        get
        {
            var fields = new List<ConnectedDeviceField>();
            if (_device.LatestConnection?.Metadata?.Runtime is { } runtime)
            {
                fields.AddRange([
                    new("Runtime", runtime.Name), new("Instance", runtime.Instance),
                    new("Profile", FirstNonEmpty(runtime.Profile)),
                    new("Execution identity", runtime.ExecutionIdentity switch
                    {
                        "desktop_user" => "Desktop user", "dedicated_user" => "Dedicated user",
                        "privileged" => "Privileged", _ => FirstNonEmpty(runtime.ExecutionIdentity),
                    }),
                    new("Effective user", FirstNonEmpty(runtime.EffectiveUserClass)),
                    new("Display backend", FirstNonEmpty(runtime.DisplayBackend).ToUpperInvariant()),
                ]);
            }

            fields.AddRange([
                new("Working directory", WorkingDirectory), new("Allowed roots", AllowedRoots), new("Permissions", Permissions),
                new("Created", CreatedAt), new("Connected", ConnectedAt), new("Disconnected", DisconnectedAt),
                new("Last seen", FormatDate(ActiveConnection?.LastHeartbeatAt ?? _device.LastSeenAt)), new("Expires", ExpiresAt),
            ]);
            return fields;
        }
    }

    internal static string FormatDuration(long? milliseconds) => milliseconds switch
    {
        null => "None",
        < 60_000 => $"{Math.Max(0, milliseconds.Value / 1000)} sec",
        < 3_600_000 => $"{milliseconds.Value / 60_000} min",
        _ => $"{milliseconds.Value / 3_600_000} hr",
    };
    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B", < 1048576 => $"{bytes / 1024d:0.0} KiB", _ => $"{bytes / 1048576d:0.0} MiB",
    };
}
