using System.Text.Json;
using System.Text.Json.Serialization;
using Gaia.Sdk.Contracts.Models.RealtimeMedia;

namespace Gaia.Sdk.Contracts.Models.ConnectedDevices
{
    public sealed class ConnectedDevicePermissions
    {
        public bool Read { get; set; }
        public bool Write { get; set; }
        public bool Shell { get; set; }
        public bool Gui { get; set; }
    }

    public sealed class ConnectedDeviceClientMetadata
    {
        public string? Kind { get; set; }
        public string? Version { get; set; }
    }

    public sealed class DeviceActionParameterOption
    {
        public string Label { get; set; } = string.Empty;
        public object? Value { get; set; }
    }

    public sealed class DeviceActionParameterDescriptor
    {
        public string Name { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public bool? Required { get; set; }
        public string? Description { get; set; }
        public object? DefaultValue { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public double? Step { get; set; }
        public string? Unit { get; set; }
        public List<DeviceActionParameterOption>? Options { get; set; }
        public bool? Advanced { get; set; }
    }

    public sealed class DeviceActionDescriptor
    {
        public string Action { get; set; } = string.Empty;
        public string Capability { get; set; } = string.Empty;
        public string CapabilityLabel { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public List<DeviceActionParameterDescriptor>? Parameters { get; set; }
    }

    public sealed class DeviceEventDescriptor
    {
        public string Event { get; set; } = string.Empty;
        public string Capability { get; set; } = string.Empty;
        public string CapabilityLabel { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public DeviceEventDelivery? Delivery { get; set; }
    }

    public sealed class DeviceEventDelivery
    {
        public string Mode { get; set; } = "best_effort";
        public long? MaximumAgeMs { get; set; }
    }

    public sealed class ConnectedDeviceActionAvailability
    {
        public string Action { get; set; } = string.Empty;
        public string Status { get; set; } = "available";
        public string? ComponentId { get; set; }
        public string? Reason { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class ConnectedDeviceConnectionMetadata
    {
        public string? DeviceName { get; set; }
        public string? Platform { get; set; }
        public ConnectedDeviceClientMetadata? Client { get; set; }
        public ConnectedDeviceRuntimeMetadata? Runtime { get; set; }
        public ConnectedDeviceEventDeliveryHealth? EventDeliveryHealth { get; set; }
    }

    public sealed class ConnectedDeviceRuntimeMetadata
    {
        public string Name { get; set; } = string.Empty;
        public string Instance { get; set; } = string.Empty;
        public string? Profile { get; set; }
        public string ExecutionIdentity { get; set; } = string.Empty;
        public string EffectiveUserClass { get; set; } = string.Empty;
        public string DisplayBackend { get; set; } = string.Empty;
    }

    public sealed class ConnectedDeviceEventDeliveryHealth
    {
        public int PendingCount { get; set; }
        public long PendingBytes { get; set; }
        public long? OldestPendingAgeMs { get; set; }
        public bool Overflowed { get; set; }
    }

    public sealed class ConnectedDeviceConnection
    {
        public string Id { get; set; } = string.Empty;
        public string? DeviceId { get; set; }
        public string SessionId { get; set; } = string.Empty;
        public string RuntimeKind { get; set; } = "local_agent";
        public string? Transport { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? Label { get; set; }
        public string? ConversationId { get; set; }
        public DateTimeOffset? ConnectedAt { get; set; }
        public DateTimeOffset? DisconnectedAt { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
        public DateTimeOffset? LastHeartbeatAt { get; set; }
        public List<string> AllowedRoots { get; set; } = new();
        public string? WorkingDirectory { get; set; }
        public ConnectedDevicePermissions Permissions { get; set; } = new();
        public ConnectedDeviceConnectionMetadata? Metadata { get; set; }
        public List<string>? SupportedActions { get; set; }
        public List<DeviceActionDescriptor>? ActionDescriptors { get; set; }
        public List<ConnectedDeviceActionAvailability>? ActionAvailability { get; set; }
        public List<string>? SupportedEvents { get; set; }
        public List<DeviceEventDescriptor>? EventDescriptors { get; set; }
        public List<RealtimeMediaSourceDescriptor>? RealtimeMediaSources { get; set; }
        public int CapabilitySnapshotVersion { get; set; }
        public string? CapabilitySnapshotCorrelationId { get; set; }
        public DateTimeOffset? CapabilitySnapshotAcceptedAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class ConnectedDevice
    {
        public string Id { get; set; } = string.Empty;
        public string? Label { get; set; }
        public string? DeviceName { get; set; }
        public string? DeviceKind { get; set; }
        public string? Platform { get; set; }
        public string RuntimeKind { get; set; } = "local_agent";
        public string? IdentityMode { get; set; }
        public string? Transport { get; set; }
        public string? MqttProvider { get; set; }
        public string? PhysicalLink { get; set; }
        public string? ParentDeviceId { get; set; }
        public string? GatewayDeviceId { get; set; }
        public string? ClientKind { get; set; }
        public string? ClientVersion { get; set; }
        public string Status { get; set; } = "offline";
        public bool Trusted { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
        public List<string>? DefaultAllowedRoots { get; set; }
        public string? DefaultWorkingDirectory { get; set; }
        public ConnectedDevicePermissions DefaultPermissions { get; set; } = new();
        public List<string>? SupportedActions { get; set; }
        public List<DeviceActionDescriptor>? ActionDescriptors { get; set; }
        public List<ConnectedDeviceActionAvailability>? ActionAvailability { get; set; }
        public List<string>? SupportedEvents { get; set; }
        public List<DeviceEventDescriptor>? EventDescriptors { get; set; }
        public List<RealtimeMediaSourceDescriptor>? RealtimeMediaSources { get; set; }
        public List<ConnectedDeviceComponent>? Components { get; set; }
        public int CapabilitySnapshotVersion { get; set; }
        public string? CapabilitySnapshotCorrelationId { get; set; }
        public DateTimeOffset? CapabilitySnapshotAcceptedAt { get; set; }
        public string? CapabilitySnapshotConnectionId { get; set; }
        public DateTimeOffset FirstSeenAt { get; set; }
        public DateTimeOffset? LastSeenAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public ConnectedDeviceConnection? LatestConnection { get; set; }
        public ConnectedDeviceHealthSummary? Health { get; set; }
    }

    public sealed class ConnectedDeviceComponent
    {
        public string Id { get; set; } = string.Empty;
        public string Type { get; set; } = string.Empty;
        public string? Label { get; set; }
        public string? Role { get; set; }
        public string? Connection { get; set; }
        public string Status { get; set; } = "unknown";
        public string? LastSeenAt { get; set; }
        public Dictionary<string, object?>? Details { get; set; }
    }

    public sealed class ConnectedDeviceActionAudit
    {
        public string Id { get; set; } = string.Empty;
        public string? DeviceId { get; set; }
        public string? ConnectionId { get; set; }
        public string? SessionId { get; set; }
        public string RuntimeKind { get; set; } = "local_agent";
        public string Action { get; set; } = string.Empty;
        public string PermissionCategory { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTimeOffset RequestedAt { get; set; }
        public DateTimeOffset? CompletedAt { get; set; }
        public string? TargetSummary { get; set; }
        public string? Error { get; set; }
    }

    public sealed class ConnectedDeviceCommandHistoryItem
    {
        public string Id { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string? DeviceId { get; set; }
        public string? DeviceLabel { get; set; }
        public string Action { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string? RuntimeKind { get; set; }
        public string? Transport { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset? DeliveredAt { get; set; }
        public DateTimeOffset? CompletedAt { get; set; }
        public DateTimeOffset? ExpiresAt { get; set; }
        public int? AttemptCount { get; set; }
        public string? OutcomeCertainty { get; set; }
        public string? ErrorSummary { get; set; }
        public string? ResultSummary { get; set; }
        public string? ActionAuditId { get; set; }
        public string? EmbeddedCommandId { get; set; }
    }

    public sealed class ConnectedDeviceEvent
    {
        public string Id { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string? ConnectionId { get; set; }
        public string SessionId { get; set; } = string.Empty;
        public string EventType { get; set; } = string.Empty;
        public object? Payload { get; set; }
        public string Severity { get; set; } = "info";
        public DateTimeOffset OccurredAt { get; set; }
        public DateTimeOffset ReceivedAt { get; set; }
    }

    public sealed class ConnectedDeviceEventRuleCondition
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }
        public string Operator { get; set; } = string.Empty;
        public string? Path { get; set; }
        public object? Value { get; set; }
        public string? Start { get; set; }
        public string? End { get; set; }
        public string? Timezone { get; set; }
    }

    public sealed class ConnectedDeviceEventRuleEffectTarget
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }
        public string Kind { get; set; } = "event_device";
        public string? DeviceId { get; set; }
    }

    public sealed class ConnectedDeviceEventRuleEffect
    {
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }
        public string Id { get; set; } = string.Empty;
        public string Type { get; set; } = "notify";
        public bool Enabled { get; set; } = true;
        public bool Required { get; set; } = true;
        public int? DelaySeconds { get; set; }
        public string? Label { get; set; }
        public string Delivery { get; set; } = "notification_only";
        public string? Title { get; set; }
        public string? Message { get; set; }
        public string? Instructions { get; set; }
        public bool? Notify { get; set; }
        public bool? NotifyOnCompletion { get; set; }
        public bool? IncludeEventMedia { get; set; }
        public ConnectedDeviceEventRuleEffectTarget? Target { get; set; }
        public string? Action { get; set; }
        public JsonElement? Payload { get; set; }
        public string? RequiredPermission { get; set; }
        public int? TimeoutMs { get; set; }
        public string? Operation { get; set; }
        public string? SourceId { get; set; }
        public string? ProfileId { get; set; }
        public int? MaximumSeconds { get; set; }
        public string? Prompt { get; set; }
        public int? FrameCount { get; set; }
        public bool? RetainEvidence { get; set; }
    }

    public sealed class ConnectedDeviceEventRule
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool Enabled { get; set; }
        public string? DeviceId { get; set; }
        public string EventType { get; set; } = string.Empty;
        public ConnectedDeviceEventRuleCondition? Condition { get; set; }
        public int CooldownSeconds { get; set; }
        public int FailureBackoffSeconds { get; set; }
        public int HourlyAttemptLimit { get; set; }
        public List<ConnectedDeviceEventRuleEffect> Effects { get; set; } = new();
        public string? OriginConversationId { get; set; }
        public string? TargetConversationId { get; set; }
        public DateTimeOffset? LastAttemptedAt { get; set; }
        public DateTimeOffset? LastTriggeredAt { get; set; }
        public DateTimeOffset? LastErrorAt { get; set; }
        public string? LastMatchedEventId { get; set; }
        public int AttemptCount { get; set; }
        public int TriggerCount { get; set; }
        public string? LastError { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class CreateConnectedDeviceEventRuleRequest
    {
        public string? Name { get; set; }
        public bool? Enabled { get; set; }
        public string? DeviceId { get; set; }
        public string EventType { get; set; } = string.Empty;
        public ConnectedDeviceEventRuleCondition? Condition { get; set; }
        public int? CooldownSeconds { get; set; }
        public int? FailureBackoffSeconds { get; set; }
        public int? HourlyAttemptLimit { get; set; }
        public List<ConnectedDeviceEventRuleEffect>? Effects { get; set; }
        public string? OriginConversationId { get; set; }
    }

    public sealed class UpdateConnectedDeviceEventRuleRequest
    {
        private string? _deviceId;
        private ConnectedDeviceEventRuleCondition? _condition;
        public string? Name { get; set; }
        public bool? Enabled { get; set; }
        public string? DeviceId { get => _deviceId; set { _deviceId = value; DeviceIdSpecified = true; } }
        [JsonIgnore]
        public bool DeviceIdSpecified { get; private set; }
        public string? EventType { get; set; }
        public ConnectedDeviceEventRuleCondition? Condition { get => _condition; set { _condition = value; ConditionSpecified = true; } }
        [JsonIgnore]
        public bool ConditionSpecified { get; private set; }
        public int? CooldownSeconds { get; set; }
        public int? FailureBackoffSeconds { get; set; }
        public int? HourlyAttemptLimit { get; set; }
        public List<ConnectedDeviceEventRuleEffect>? Effects { get; set; }
        public string? OriginConversationId { get; set; }
    }

    public sealed class ConnectedDeviceEventRulesResponse
    {
        public List<ConnectedDeviceEventRule> Rules { get; set; } = new();
    }

    public sealed class ConnectedDeviceEventRuleResponse
    {
        public ConnectedDeviceEventRule Rule { get; set; } = new();
    }

    public sealed class ConnectedDeviceHealthIssue
    {
        public string EventType { get; set; } = string.Empty;
        public string Severity { get; set; } = string.Empty;
        public DateTimeOffset OccurredAt { get; set; }
        public DateTimeOffset ReceivedAt { get; set; }
    }

    public sealed class ConnectedDeviceHealthSummary
    {
        public string Status { get; set; } = string.Empty;
        public DateTimeOffset? LastSeenAt { get; set; }
        public DateTimeOffset? LastHeartbeatAt { get; set; }
        public DateTimeOffset? LastEventAt { get; set; }
        public ConnectedDeviceHealthIssue? LastIssue { get; set; }
        public int ActiveConnectionCount { get; set; }
        public int RecentReconnectCount { get; set; }
        public int ArtifactPendingCount { get; set; }
        public long ArtifactPendingBytes { get; set; }
        public long? ArtifactOldestPendingAgeMs { get; set; }
    }

    public sealed class LocalAgentSession
    {
        public string SessionId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string? Label { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
    }

    public sealed class CreateLocalAgentSessionRequest
    {
        public string? Label { get; set; }
        public int? ExpiresInMinutes { get; set; }
    }

    public sealed class CreateConnectedDeviceEnrollmentRequest
    {
        public string? Label { get; set; }
        public string? DeviceKind { get; set; }
        public string? DeviceName { get; set; }
        public string RuntimeKind { get; set; } = "local_agent";
        public string? Transport { get; set; }
        public int? ExpiresInMinutes { get; set; }
    }

    public sealed class ConnectedDeviceEnrollment
    {
        public string Id { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string? RequestedLabel { get; set; }
        public string? RequestedDeviceKind { get; set; }
        public string? RequestedDeviceName { get; set; }
        public string RuntimeKind { get; set; } = "local_agent";
        public string? RequestedTransport { get; set; }
        [JsonIgnore]
        public bool CanRevoke => Status == "pending" && ExpiresAt > DateTimeOffset.UtcNow;
        public DateTimeOffset ExpiresAt { get; set; }
        public DateTimeOffset? ConsumedAt { get; set; }
        public DateTimeOffset? RevokedAt { get; set; }
        public string? DeviceId { get; set; }
        public string? CredentialId { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    public sealed class CreateConnectedDeviceEnrollmentResponse
    {
        public ConnectedDeviceEnrollment Enrollment { get; set; } = new();
        public string UserCode { get; set; } = string.Empty;
    }

    public sealed class ConnectedDeviceEnrollmentsResponse
    {
        public List<ConnectedDeviceEnrollment> Enrollments { get; set; } = new();
    }

    public sealed class ConnectedDeviceEnrollmentResponse
    {
        public ConnectedDeviceEnrollment Enrollment { get; set; } = new();
    }

    public sealed class ConnectedDeviceCredential
    {
        public string Id { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string Method { get; set; } = "device_key";
        public string KeyPrefix { get; set; } = string.Empty;
        public List<string> Scopes { get; set; } = new();
        public DateTimeOffset? ExpiresAt { get; set; }
        public DateTimeOffset? RotatedAt { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }

    public sealed class RotateConnectedDeviceCredentialResponse
    {
        public ConnectedDeviceCredential Credential { get; set; } = new();
        public string DeviceId { get; set; } = string.Empty;
        public string KeyPrefix { get; set; } = string.Empty;
        public string DeviceKey { get; set; } = string.Empty;
    }

    public sealed class ConnectedDeviceRuntime
    {
        public string Name { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string RuntimeKind { get; set; } = "local_agent";
        public string? IdentityMode { get; set; }
        public string? Transport { get; set; }
        public List<string>? SupportedTransports { get; set; }
        public string? MqttProvider { get; set; }
        public string? PhysicalLink { get; set; }
        public string? GatewayDeviceId { get; set; }
        public string? Description { get; set; }
        public string? DefaultDeviceKind { get; set; }
        public string? DefaultLabel { get; set; }
        public string? ExampleDeviceName { get; set; }
    }

    public sealed class ConnectedDevicesListResponse
    {
        public List<ConnectedDevice> Devices { get; set; } = new();
    }

    public sealed class ConnectedDeviceRuntimesResponse
    {
        public List<ConnectedDeviceRuntime> Runtimes { get; set; } = new();
    }

    public sealed class ConnectedDeviceAuditResponse
    {
        public List<ConnectedDeviceActionAudit> Audit { get; set; } = new();
    }

    public sealed class ConnectedDeviceEventsResponse
    {
        public List<ConnectedDeviceEvent> Events { get; set; } = new();
    }

    public sealed class ConnectedDeviceCommandsResponse
    {
        public List<ConnectedDeviceCommandHistoryItem> Commands { get; set; } = new();
    }
}
