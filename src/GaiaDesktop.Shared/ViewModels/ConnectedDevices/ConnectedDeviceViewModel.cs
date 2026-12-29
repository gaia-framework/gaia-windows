using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using System.Globalization;
using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.ConnectedDevices
{
    public sealed partial class ConnectedDeviceViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private const string MissingValueLabel = "Not reported";

        private readonly ConnectedDevice _device;
        private readonly List<ConnectedDeviceEventViewModel> _recentEvents;

        public ConnectedDeviceViewModel(ConnectedDevice device, IReadOnlyList<ConnectedDeviceEvent>? recentEvents = null)
        {
            _device = device;
            _recentEvents = (recentEvents ?? Array.Empty<ConnectedDeviceEvent>())
                .OrderByDescending(deviceEvent => deviceEvent.OccurredAt)
                .Take(3)
                .Select(deviceEvent => new ConnectedDeviceEventViewModel(deviceEvent, GetEventLabel(device, deviceEvent.EventType)))
                .ToList();
        }

        public string Id => _device.Id;
        public string Title => FirstNonEmpty(_device.Label, _device.DeviceName, "Unlabeled local agent");
        public string Status => _device.Status;
        public string RuntimeName => GetRuntimeName(_device.ClientKind);
        public string StatusText => CultureInfo.InvariantCulture.TextInfo.ToTitleCase((_device.Status ?? "offline").Replace("_", " "));
        public int StatusSortRank
        {
            get
            {
                if (IsOnline)
                    return 0;

                if (IsRevoked)
                    return 2;

                return 1;
            }
        }
        public bool IsOnline => string.Equals(_device.Status, "online", StringComparison.OrdinalIgnoreCase);
        public bool IsRevoked => string.Equals(_device.Status, "revoked", StringComparison.OrdinalIgnoreCase);
        public string PlatformText => FirstNonEmpty(_device.Platform, "Unknown platform");
        public string ClientVersionText => FirstNonEmpty(_device.ClientVersion, "Unknown version");
        public string IdentityText => FormatIdentityMode(_device.IdentityMode);
        public string TransportText => FormatTransport(_device.RuntimeKind, _device.Transport);
        public string PhysicalLinkText => FormatPhysicalLink(_device.PhysicalLink);
        public IReadOnlyList<string> MetadataBadges => new[]
        {
            IdentityText,
            TransportText,
            PhysicalLinkText,
        }.Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
        public string MetadataSummary => string.Join(" - ", new[]
        {
            IdentityText,
            TransportText,
            PhysicalLinkText,
        }.Where(value => !string.IsNullOrWhiteSpace(value)));

        public string WorkingDirectory => FirstNonEmpty(ActiveConnection?.WorkingDirectory, _device.DefaultWorkingDirectory, MissingValueLabel);
        public string ShortWorkingDirectory => CompactPath(WorkingDirectory, 48);
        public string AllowedRoots => FormatRoots(ActiveConnection?.AllowedRoots ?? _device.DefaultAllowedRoots);
        public string PrimaryRootSummary => FormatPrimaryRoot(ActiveConnection?.AllowedRoots ?? _device.DefaultAllowedRoots);
        public string Permissions => FormatPermissions(ActiveConnection?.Permissions ?? _device.DefaultPermissions);
        public IReadOnlyList<string> PermissionLabels => GetPermissionLabels(ActiveConnection?.Permissions ?? _device.DefaultPermissions);
        public IReadOnlyList<string> CapabilityLabels => GetCapabilityLabels(_device);
        public IReadOnlyList<ConnectedDeviceCapabilityViewModel> CapabilityGroups => GetCapabilityGroups(_device);
        public bool HasCapabilities => CapabilityLabels.Count > 0;
        public bool HasCapabilityDetails => CapabilityGroups.Count > 0;
        public IReadOnlyList<ConnectedDeviceComponentViewModel> Components => GetComponents(_device);
        public bool HasComponents => Components.Count > 0;
        public string CapabilityStateText => FormatCapabilityState(ActiveConnection?.CapabilitySnapshotAcceptedAt ?? _device.CapabilitySnapshotAcceptedAt);
        public bool HasCapabilityState => !string.IsNullOrWhiteSpace(CapabilityStateText);
        public IReadOnlyList<ConnectedDeviceEventViewModel> RecentEvents => _recentEvents;
        public bool HasRecentEvents => _recentEvents.Count > 0;
        public bool HasHealth => _device.Health != null;
        public string HealthHeartbeat => FormatDate(_device.Health?.LastHeartbeatAt ?? _device.Health?.LastSeenAt);
        public string HealthLastEvent => FormatDate(_device.Health?.LastEventAt);
        public string HealthConnections => _device.Health == null ? MissingValueLabel : $"{_device.Health.ActiveConnectionCount} active, {_device.Health.RecentReconnectCount} reconnects in 24h";
        public string HealthLastIssue => _device.Health?.LastIssue == null ? "None" : $"{_device.Health.LastIssue.EventType} ({_device.Health.LastIssue.Severity})";
        public bool HasHealthLastIssue => _device.Health?.LastIssue != null;
        public int DegradedComponentCount => IsRevoked ? 0 : Components.Count(component => component.Status is "Degraded" or "Offline");
        public string ArtifactHealthText => _device.Health == null ? "Artifact staging not reported" : $"Pending artifacts: {_device.Health.ArtifactPendingCount}; staged bytes: {_device.Health.ArtifactPendingBytes:N0}; oldest: {FormatAge(_device.Health.ArtifactOldestPendingAgeMs)}";
        public string EventDeliveryHealthText
        {
            get
            {
                if (_device.LatestConnection?.Metadata?.EventDeliveryHealth is not { } health)
                    return "Event delivery not reported";

                return $"Event delivery: {(health.Overflowed ? "Overflowed" : "Healthy")}; pending {health.PendingCount}; queued bytes {health.PendingBytes:N0}; oldest {FormatAge(health.OldestPendingAgeMs)}";
            }
        }
        public string LinuxRuntimeText => _device.LatestConnection?.Metadata?.Runtime is not { } runtime ? string.Empty : $"{runtime.Name} / {runtime.Instance} / {runtime.Profile} / {runtime.ExecutionIdentity} / {runtime.EffectiveUserClass} / {runtime.DisplayBackend}";
        public string MqttProviderText
        {
            get
            {
                if (_device.MqttProvider == "azure_event_grid")
                    return "Azure Event Grid MQTT";

                if (_device.Transport == "mqtt")
                    return "MQTT 5";

                return string.Empty;
            }
        }
        public string CreatedAt => FormatDate(_device.CreatedAt);
        public string ExpiresAt => FormatDate(_device.LatestConnection?.ExpiresAt);
        private static string FormatAge(long? milliseconds) => milliseconds.HasValue ? $"{Math.Max(0, milliseconds.Value) / 1000:N0}s" : "None";
        public string LastSeen => FormatDate(_device.LastSeenAt ?? _device.LatestConnection?.LastHeartbeatAt);
        public DateTimeOffset LastSeenSortValue => _device.LastSeenAt ?? _device.LatestConnection?.LastHeartbeatAt ?? _device.LatestConnection?.ConnectedAt ?? DateTimeOffset.MinValue;
        public DateTimeOffset ActivitySortValue
        {
            get
            {
                if (LastSeenSortValue != DateTimeOffset.MinValue)
                    return LastSeenSortValue;

                if (_device.UpdatedAt != default)
                    return _device.UpdatedAt;

                return _device.CreatedAt;
            }
        }
        public bool NeedsAttention => !IsRevoked && (!IsOnline || DegradedComponentCount > 0);
        public string ConnectedAt => FormatDate(_device.LatestConnection?.ConnectedAt);
        public string DisconnectedAt => FormatDate(_device.LatestConnection?.DisconnectedAt);
        public string UpdatedAt => FormatDate(_device.UpdatedAt);
        public bool CanDisconnect => IsOnline;
        public bool CanRevoke => !IsRevoked;
        public bool CanRotate => !IsRevoked && _device.MqttProvider != "azure_event_grid";
        public string RotateLabel => _device.MqttProvider == "azure_event_grid" ? "Rotate on device" : "Rotate key";
        public IReadOnlyList<Gaia.Sdk.Contracts.Models.RealtimeMedia.RealtimeMediaSourceDescriptor> RealtimeMediaSources =>
            _device.LatestConnection?.RealtimeMediaSources
            ?? (IReadOnlyList<Gaia.Sdk.Contracts.Models.RealtimeMedia.RealtimeMediaSourceDescriptor>?)_device.RealtimeMediaSources
            ?? Array.Empty<Gaia.Sdk.Contracts.Models.RealtimeMedia.RealtimeMediaSourceDescriptor>();
        public bool HasRealtimeMedia => IsOnline && RealtimeMediaSources.Count > 0;
        public string GetEventDisplayLabel(string eventType) => GetEventLabel(_device, eventType);

        private static string FirstNonEmpty(params string?[] values)
        {
            return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? MissingValueLabel;
        }

        private static string FormatRoots(List<string>? roots)
        {
            if (roots == null || roots.Count == 0)
            {
                return MissingValueLabel;
            }

            return string.Join(Environment.NewLine, roots);
        }

        private static string FormatPermissions(ConnectedDevicePermissions? permissions)
        {
            var enabled = GetPermissionLabels(permissions);
            return enabled.Count == 0 ? "none" : string.Join(", ", enabled);
        }

        private static string FormatCapabilityState(DateTimeOffset? acceptedAt)
        {
            if (acceptedAt == null)
            {
                return string.Empty;
            }

            var age = DateTimeOffset.Now - acceptedAt.Value.ToLocalTime();
            if (age.TotalSeconds < 60)
            {
                return $"Capability state accepted {Math.Max(0, Math.Round(age.TotalSeconds)):0}s ago";
            }

            if (age.TotalMinutes < 60)
            {
                return $"Capability state accepted {Math.Round(age.TotalMinutes):0}m ago";
            }

            if (age.TotalHours < 24)
            {
                return $"Capability state accepted {Math.Round(age.TotalHours):0}h ago";
            }

            return $"Capability state accepted {Math.Round(age.TotalDays):0}d ago";
        }

        private static string FormatIdentityMode(string? identityMode)
        {
            return identityMode switch
            {
                "bridged" => "Bridged device",
                "subdevice" => "Subdevice",
                _ => "Standalone device",
            };
        }

        private static string FormatTransport(string? runtimeKind, string? transport)
        {
            if (string.Equals(runtimeKind, "embedded_http", StringComparison.OrdinalIgnoreCase))
            {
                return "Embedded HTTP";
            }

            return transport switch
            {
                "embedded_http" => "Embedded HTTP",
                "usb_serial_bridge" => "USB serial bridge",
                "mqtt" => "MQTT 5",
                _ => "Local-agent WebSocket",
            };
        }

        private static string FormatPhysicalLink(string? physicalLink)
        {
            return physicalLink switch
            {
                "wifi" => "Wi-Fi",
                "usb-serial" => "USB serial",
                "websocket" => "WebSocket",
                null or "" => string.Empty,
                _ => physicalLink,
            };
        }

        private static string GetRuntimeName(string? clientKind)
        {
            var value = (clientKind ?? string.Empty).Trim();
            const string suffix = "-device-runtime";
            return value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                ? value[..^suffix.Length]
                : string.Empty;
        }

        private static IReadOnlyList<string> GetPermissionLabels(ConnectedDevicePermissions? permissions)
        {
            if (permissions == null)
            {
                return Array.Empty<string>();
            }

            var enabled = new List<string>();
            if (permissions.Read) enabled.Add("read");
            if (permissions.Write) enabled.Add("write");
            if (permissions.Shell) enabled.Add("shell");
            if (permissions.Gui) enabled.Add("gui");
            return enabled;
        }

        private static IReadOnlyList<string> GetCapabilityLabels(ConnectedDevice device)
        {
            var groups = GetCapabilityGroups(device);
            if (groups.Count > 0)
            {
                return groups.Select(group => group.Label).ToList();
            }

            var supportedActions = GetActiveConnection(device)?.SupportedActions ?? device.SupportedActions;
            return supportedActions is { Count: > 0 } || (GetActiveConnection(device)?.SupportedEvents ?? device.SupportedEvents) is { Count: > 0 }
                ? new[] { "Custom actions" }
                : Array.Empty<string>();
        }

        private static List<ConnectedDeviceComponentViewModel> GetComponents(ConnectedDevice device)
        {
            return (device.Components ?? new List<ConnectedDeviceComponent>())
                .Where(component => !string.IsNullOrWhiteSpace(component.Id))
                .Select(component => new ConnectedDeviceComponentViewModel(component, device.Status == "online"))
                .ToList();
        }

        private static IReadOnlyList<ConnectedDeviceCapabilityViewModel> GetCapabilityGroups(ConnectedDevice device)
        {
            var actionDescriptors = GetActiveConnection(device)?.ActionDescriptors ?? device.ActionDescriptors;
            var availabilityByAction = (GetActiveConnection(device)?.ActionAvailability ?? device.ActionAvailability ?? new List<ConnectedDeviceActionAvailability>())
                .Where(entry => !string.IsNullOrWhiteSpace(entry.Action))
                .ToDictionary(entry => entry.Action, StringComparer.OrdinalIgnoreCase);
            var eventDescriptors = GetActiveConnection(device)?.EventDescriptors ?? device.EventDescriptors;
            var descriptors = new List<ConnectedDeviceActionDescriptorViewModelInput>();

            if (actionDescriptors != null)
            {
                descriptors.AddRange(actionDescriptors
                    .Where(descriptor => !string.IsNullOrWhiteSpace(descriptor.Action)
                        && !string.IsNullOrWhiteSpace(descriptor.Capability)
                        && !string.IsNullOrWhiteSpace(descriptor.CapabilityLabel)
                        && !string.IsNullOrWhiteSpace(descriptor.Label))
                    .Select(descriptor => new ConnectedDeviceActionDescriptorViewModelInput(
                        descriptor.Action,
                        descriptor.Capability,
                        descriptor.CapabilityLabel,
                        descriptor.Label,
                        descriptor.Kind,
                        GetEffectiveAvailability(device, descriptor.Action, availabilityByAction))));
            }

            if (eventDescriptors != null)
            {
                descriptors.AddRange(eventDescriptors
                    .Where(descriptor => !string.IsNullOrWhiteSpace(descriptor.Event)
                        && !string.IsNullOrWhiteSpace(descriptor.Capability)
                        && !string.IsNullOrWhiteSpace(descriptor.CapabilityLabel)
                        && !string.IsNullOrWhiteSpace(descriptor.Label))
                    .Select(descriptor => new ConnectedDeviceActionDescriptorViewModelInput(
                        descriptor.Event,
                        descriptor.Capability,
                        descriptor.CapabilityLabel,
                        descriptor.Label,
                        "sensor",
                        null,
                        true,
                        descriptor.Delivery)));
            }

            if (descriptors.Count == 0)
            {
                return Array.Empty<ConnectedDeviceCapabilityViewModel>();
            }

            return descriptors
                .GroupBy(descriptor => descriptor.Capability)
                .Select(group => new ConnectedDeviceCapabilityViewModel(
                    group.Key,
                    group.First().CapabilityLabel,
                    group
                        .OrderBy(descriptor => descriptor.Label, StringComparer.CurrentCultureIgnoreCase)
                        .Select(descriptor => new ConnectedDeviceActionDescriptorViewModel(descriptor.Label, descriptor.Kind, descriptor.Availability, descriptor.IsEvent, descriptor.Delivery))
                        .ToList()))
                .OrderBy(group => group.Label, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static string GetEventLabel(ConnectedDevice device, string eventType)
        {
            var descriptors = GetActiveConnection(device)?.EventDescriptors ?? device.EventDescriptors;
            var descriptor = descriptors?.FirstOrDefault(candidate =>
                string.Equals(candidate.Event, eventType, StringComparison.OrdinalIgnoreCase));
            return FirstNonEmpty(descriptor?.Label, eventType);
        }

        private static string FormatPrimaryRoot(List<string>? roots)
        {
            if (roots == null || roots.Count == 0)
            {
                return MissingValueLabel;
            }

            var suffix = roots.Count > 1 ? $" +{roots.Count - 1}" : string.Empty;
            return $"{CompactPath(roots[0], 52)}{suffix}";
        }

        private static string CompactPath(string path, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(path) || path == MissingValueLabel || path.Length <= maxLength)
            {
                return path;
            }

            var keep = Math.Max(8, (maxLength - 3) / 2);
            return $"{path[..keep]}...{path[^keep..]}";
        }

        private static string FormatDate(DateTimeOffset? value)
        {
            return value?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? MissingValueLabel;
        }
    }

    internal sealed record ConnectedDeviceActionDescriptorViewModelInput(
        string Action,
        string Capability,
        string CapabilityLabel,
        string Label,
        string Kind,
        ConnectedDeviceActionAvailability? Availability,
        bool IsEvent = false,
        DeviceEventDelivery? Delivery = null);

    public sealed class ConnectedDeviceCapabilityViewModel
    {
        public ConnectedDeviceCapabilityViewModel(string key, string label, IReadOnlyList<ConnectedDeviceActionDescriptorViewModel> actions)
        {
            Key = key;
            Label = label;
            Actions = actions;
        }

        public string Key { get; }
        public string Label { get; }
        public IReadOnlyList<ConnectedDeviceActionDescriptorViewModel> Actions { get; }
    }

    public sealed class ConnectedDeviceActionDescriptorViewModel
    {
        public ConnectedDeviceActionDescriptorViewModel(string label, string kind, ConnectedDeviceActionAvailability? availability, bool isEvent = false, DeviceEventDelivery? delivery = null)
        {
            IsEvent = isEvent;
            DeliveryText = isEvent ? FormatDelivery(delivery) : string.Empty;
            Label = label;
            IsActuator = !string.Equals(kind, "sensor", StringComparison.OrdinalIgnoreCase);
            IsAvailable = availability == null || string.Equals(availability.Status, "available", StringComparison.OrdinalIgnoreCase);
            StatusText = availability?.Reason ?? availability?.Status ?? string.Empty;
        }

        public bool IsEvent { get; }
        public string KindText => IsEvent ? "Event" : "Action";
        public string DeliveryText { get; }
        public bool HasStatus => !string.IsNullOrEmpty(StatusText);
        private static string FormatDelivery(DeviceEventDelivery? delivery)
        {
            var mode = delivery?.Mode switch
            {
                "latest_state" => "Latest state",
                "durable_event" => "Durable",
                _ => "Best effort",
            };
            return delivery?.MaximumAgeMs is > 0 ? $"{mode} · {ConnectedDeviceViewModel.FormatDuration(delivery.MaximumAgeMs)}" : mode;
        }
        public string Label { get; }
        public bool IsActuator { get; }
        public bool IsAvailable { get; }
        public string StatusText { get; }
        public string BackgroundColor
        {
            get
            {
                if (!IsAvailable)
                    return "#2B2F36";

                if (IsActuator)
                    return "#1F4F4A";

                return "#3A3E46";
            }
        }
        public string BorderColor
        {
            get
            {
                if (!IsAvailable)
                    return "#4B5563";

                if (IsActuator)
                    return "#2DD4BF";

                return "#59616E";
            }
        }
        public string TextColor
        {
            get
            {
                if (!IsAvailable)
                    return "#94A3B8";

                if (IsActuator)
                    return "#99F6E4";

                return "#D6DEE8";
            }
        }
    }

    public sealed class ConnectedDeviceComponentViewModel
    {
        public ConnectedDeviceComponentViewModel(ConnectedDeviceComponent component, bool parentOnline = true)
        {
            Id = component.Id;
            Label = string.IsNullOrWhiteSpace(component.Label) ? component.Id : component.Label;
            Status = CultureInfo.InvariantCulture.TextInfo.ToTitleCase((parentOnline ? component.Status ?? "unknown" : "offline").Replace("_", " "));
            Details = string.Join(" - ", new[]
            {
                component.Type,
                component.Role,
                component.Connection,
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            LastSeen = FormatLastSeen(component.LastSeenAt);
            StatusReason = parentOnline ? string.Empty : "Parent device offline";
        }

        public string Id { get; }
        public string Label { get; }
        public string Details { get; }
        public string Status { get; }
        public string LastSeen { get; }
        public bool HasLastSeen => !string.IsNullOrEmpty(LastSeen);
        public string StatusReason { get; }

        private static string FormatLastSeen(string? value)
        {
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
                ? parsed.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
                : string.Empty;
        }
    }

    public sealed class ConnectedDeviceEventViewModel
    {
        private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };
        private readonly ConnectedDeviceEvent _deviceEvent;

        public ConnectedDeviceEventViewModel(ConnectedDeviceEvent deviceEvent, string label, string? deviceName = null)
        {
            _deviceEvent = deviceEvent;
            DeviceText = string.IsNullOrEmpty(deviceName) ? deviceEvent.DeviceId : deviceName;
            Label = label;
            Value = FormatEventValue(deviceEvent.Payload);
            HasMedia = HasMediaReference(deviceEvent.Payload);
            Timestamp = deviceEvent.OccurredAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        }

        public string Label { get; }
        public string Value { get; }
        public bool HasMedia { get; }
        public string Timestamp { get; }
        public string Id => _deviceEvent.Id;
        public string DeviceId => _deviceEvent.DeviceId;
        public string DeviceText { get; }
        public string EventType => _deviceEvent.EventType;
        public string Severity => _deviceEvent.Severity;
        public string OccurredText => _deviceEvent.OccurredAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        public string ReceivedText => _deviceEvent.ReceivedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        public string PayloadJson => FormatPayloadJson(_deviceEvent.Payload);
        public string? ConversationId => _deviceEvent.Payload is JsonElement { ValueKind: JsonValueKind.Object } payload && payload.TryGetProperty("conversationId", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        public bool HasConversation => !string.IsNullOrWhiteSpace(ConversationId);
        public IReadOnlyList<string> MediaIds
        {
            get
            {
                if (_deviceEvent.Payload is not JsonElement { ValueKind: JsonValueKind.Object } payload) return Array.Empty<string>();
                var ids = new List<string>();
                if (payload.TryGetProperty("mediaId", out var single) && single.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(single.GetString())) ids.Add(single.GetString()!);
                if (payload.TryGetProperty("mediaIds", out var multiple) && multiple.ValueKind == JsonValueKind.Array)
                    ids.AddRange(multiple.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!).Where(value => !string.IsNullOrWhiteSpace(value)));
                return ids.Distinct().ToList();
            }
        }

        private static string FormatEventValue(object? payload)
        {
            if (payload is null)
            {
                return "Reported";
            }

            if (payload is JsonElement element)
            {
                if (TryGetTemperature(element, out var temperature))
                {
                    return temperature;
                }

                if (element.ValueKind == JsonValueKind.String)
                {
                    return element.GetString() ?? "Reported";
                }

                if (element.ValueKind == JsonValueKind.Object || element.ValueKind == JsonValueKind.Array)
                {
                    var text = element.GetRawText();
                    return text.Length <= 64 ? text : $"{text[..61]}...";
                }
            }

            var value = Convert.ToString(payload, CultureInfo.CurrentCulture);
            return string.IsNullOrWhiteSpace(value) ? "Reported" : value;
        }

        private static bool HasMediaReference(object? payload)
        {
            if (payload is not JsonElement element || element.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (element.TryGetProperty("mediaId", out var mediaId) && mediaId.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(mediaId.GetString()))
            {
                return true;
            }

            if (!element.TryGetProperty("mediaIds", out var mediaIds) || mediaIds.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var item in mediaIds.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FormatPayloadJson(object? payload)
        {
            try
            {
                return JsonSerializer.Serialize(payload, IndentedJsonOptions);
            }
            catch
            {
                return Convert.ToString(payload, CultureInfo.CurrentCulture) ?? "null";
            }
        }

        private static bool TryGetTemperature(JsonElement element, out string value)
        {
            value = string.Empty;
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("celsius", out var celsius))
            {
                return false;
            }

            if (celsius.ValueKind != JsonValueKind.Number || !celsius.TryGetDouble(out var celsiusValue))
            {
                return false;
            }

            value = $"{celsiusValue:0.#} C";
            return true;
        }
    }

    public sealed class ConnectedDeviceCommandHistoryItemViewModel
    {
        private readonly ConnectedDeviceCommandHistoryItem _command;

        public ConnectedDeviceCommandHistoryItemViewModel(ConnectedDeviceCommandHistoryItem command)
        {
            _command = command;
        }

        public string Id => _command.Id;
        public string? DeviceId => _command.DeviceId;
        public bool IsFailed => _command.Status is "error" or "failed" or "timeout" or "expired" or "blocked" or "canceled";
        public string DeviceText
        {
            get
            {
                if (string.IsNullOrWhiteSpace(_command.DeviceLabel))
                {
                    if (string.IsNullOrWhiteSpace(_command.DeviceId))
                        return "Unknown device";

                    return _command.DeviceId;
                }

                return _command.DeviceLabel;
            }
        }
        public string Action => string.IsNullOrWhiteSpace(_command.Action) ? "Unknown action" : _command.Action;
        public string Status => CultureInfo.InvariantCulture.TextInfo.ToTitleCase((_command.Status ?? "unknown").Replace("_", " "));
        public string Kind => _command.Kind == "embedded_command" ? "Embedded job" : "Action audit";
        public string TransportText => FormatTransport(_command.RuntimeKind, _command.Transport);
        public string CreatedText => FormatDate(_command.CreatedAt);
        public string DeliveredText => FormatNullableDate(_command.DeliveredAt);
        public string CompletedText => FormatNullableDate(_command.CompletedAt);
        public string ExpiresText => FormatNullableDate(_command.ExpiresAt);
        public string OutcomeText => _command.OutcomeCertainty switch { "known" => "Known", "unknown" => "Unknown", _ => "Not reported" };
        public string ErrorText => _command.ErrorSummary ?? "None";
        public string ResultText => _command.ResultSummary ?? "Not reported";
        public string AttemptsText => $"{Math.Max(0, _command.AttemptCount ?? 0)} attempts";
        public string SummaryText => FirstNonEmpty(_command.ErrorSummary, _command.ResultSummary, "No result summary");
        public bool HasSummary => !string.IsNullOrWhiteSpace(_command.ErrorSummary) || !string.IsNullOrWhiteSpace(_command.ResultSummary);

        private static string FirstNonEmpty(params string?[] values)
        {
            return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
        }

        private static string FormatTransport(string? runtimeKind, string? transport)
        {
            if (transport == "mqtt") return "MQTT 5";
            if (string.Equals(runtimeKind, "embedded_http", StringComparison.OrdinalIgnoreCase)
                || string.Equals(transport, "embedded_http", StringComparison.OrdinalIgnoreCase))
            {
                return "Embedded HTTP";
            }

            if (string.Equals(transport, "usb_serial_bridge", StringComparison.OrdinalIgnoreCase))
            {
                return "USB serial bridge";
            }

            return "Local-agent WebSocket";
        }

        private static string FormatDate(DateTimeOffset value)
        {
            return value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        }

        private static string FormatNullableDate(DateTimeOffset? value)
        {
            return value?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "Not reported";
        }
    }

    public sealed partial class ConnectedDeviceEventRuleViewModel
    {
        private readonly ConnectedDeviceEventRule _rule;
        private readonly IReadOnlyList<ConnectedDevice> _devices;

        public ConnectedDeviceEventRuleViewModel(ConnectedDeviceEventRule rule, IReadOnlyList<ConnectedDevice> devices)
        {
            _rule = rule;
            _devices = devices;
        }

        public string Id => _rule.Id;
        public string Name => string.IsNullOrWhiteSpace(_rule.Name) ? "Device rule" : _rule.Name;
        public bool Enabled => _rule.Enabled;
        public string EnabledText => Enabled ? "Enabled" : "Paused";
        public string EventType => _rule.EventType;
        public string DeviceText => string.IsNullOrWhiteSpace(_rule.DeviceId)
            ? "Any device"
            : _devices.FirstOrDefault(device => string.Equals(device.Id, _rule.DeviceId, StringComparison.OrdinalIgnoreCase))?.Label
                ?? _rule.DeviceId;
        public IReadOnlyList<ConnectedDeviceRuleEffectBadgeViewModel> EffectBadges => _rule.Effects
            .Where(effect => effect.Enabled)
            .Select(effect => new ConnectedDeviceRuleEffectBadgeViewModel(effect.Type, effect.DelaySeconds))
            .ToList();
        public string ActionText => EffectBadges.Count == 0
            ? "No effects"
            : string.Join(", ", EffectBadges.Select(effect => effect.Label));
        public string LastAttemptedText => _rule.LastAttemptedAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "Never attempted";
        public string LastTriggeredText => _rule.LastTriggeredAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "Never succeeded";
        public string LastAttemptedDisplayText => $"Last attempted: {LastAttemptedText}";
        public string LastTriggeredDisplayText => $"Last succeeded: {LastTriggeredText}";
        public string TriggerCountText => $"{_rule.AttemptCount} attempts, {_rule.TriggerCount} successes";
        public string AttemptSummaryText => $"{_rule.AttemptCount} {(_rule.AttemptCount == 1 ? "attempt" : "attempts")} · {_rule.TriggerCount} {(_rule.TriggerCount == 1 ? "success" : "successes")}";
        public string ToggleActionText => Enabled ? "Pause" : "Enable";
        public string? LastError => _rule.LastError;
        public bool HasLastError => !string.IsNullOrWhiteSpace(_rule.LastError);

        public ConnectedDeviceEventRule Model => _rule;
        public string? ConversationId => _rule.TargetConversationId ?? _rule.OriginConversationId;
        public bool HasConversation => !string.IsNullOrWhiteSpace(ConversationId);
    }

    public sealed class ConnectedDeviceRuleEffectBadgeViewModel
    {
        public ConnectedDeviceRuleEffectBadgeViewModel(string type, int? delaySeconds)
        {
            Type = type;
            DelaySeconds = delaySeconds;
        }

        public string Type { get; }
        public int? DelaySeconds { get; }
        public string Label => Type switch
        {
            "run_ai" => "AI run",
            "post_message" => "Message",
            "invoke_device_action" => "Device action",
            "realtime_media" => "Camera",
            "notify" => "Notify",
            _ => Type,
        } + (DelaySeconds is > 0 ? $" +{DelaySeconds}s" : string.Empty);
    }
}
