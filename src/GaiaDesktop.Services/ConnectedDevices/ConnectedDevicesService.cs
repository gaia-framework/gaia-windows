using Gaia.Sdk.ConnectedDevices;
using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using GaiaDesktop.Shared.Services.ConnectedDevices;

namespace GaiaDesktop.Services.ConnectedDevices
{
    public sealed class ConnectedDevicesService : IConnectedDevicesService
    {
        private readonly IConnectedDevicesClient _client;

        public ConnectedDevicesService(IConnectedDevicesClient client)
        {
            _client = client;
        }

        public Task<IReadOnlyList<ConnectedDevice>> ListDevicesAsync(CancellationToken cancellationToken = default)
        {
            return _client.ListDevicesAsync(cancellationToken);
        }

        public Task<ConnectedDevice> DisconnectDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            return _client.DisconnectDeviceAsync(deviceId, cancellationToken);
        }

        public Task<ConnectedDevice> RevokeDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            return _client.RevokeDeviceAsync(deviceId, cancellationToken);
        }

        public Task DeleteDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            return _client.DeleteDeviceAsync(deviceId, cancellationToken);
        }

        public Task<IReadOnlyList<ConnectedDeviceActionAudit>> ListAuditAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            return _client.ListAuditAsync(deviceId, cancellationToken);
        }

        public Task<IReadOnlyList<ConnectedDeviceEvent>> ListEventsAsync(string deviceId, int limit = 3, int offset = 0, CancellationToken cancellationToken = default)
        {
            return _client.ListEventsAsync(deviceId, limit, offset, cancellationToken);
        }

        public Task<IReadOnlyList<ConnectedDeviceEvent>> ListFleetEventsAsync(string? deviceId = null, string? eventType = null, string? severity = null, bool? hasMedia = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
        => ListFleetEventsAsync(null, null, deviceId, eventType, severity, hasMedia, limit, offset, cancellationToken);

        public Task<IReadOnlyList<ConnectedDeviceEvent>> ListFleetEventsAsync(DateTimeOffset? fromTime, DateTimeOffset? beforeTime, string? deviceId = null, string? eventType = null, string? severity = null, bool? hasMedia = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
        {
            return _client.ListFleetEventsAsync(fromTime, beforeTime, deviceId, eventType, severity, hasMedia, limit, offset, cancellationToken);
        }

        public Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListCommandsAsync(string? deviceId = null, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
        => ListCommandsAsync(null, null, deviceId, status, action, runtimeKind, limit, offset, cancellationToken);

        public Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListCommandsAsync(DateTimeOffset? fromTime, DateTimeOffset? beforeTime, string? deviceId = null, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
        {
            return _client.ListCommandsAsync(fromTime, beforeTime, deviceId, status, action, runtimeKind, limit, offset, cancellationToken);
        }

        public Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListDeviceCommandsAsync(string deviceId, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
        {
            return _client.ListDeviceCommandsAsync(deviceId, status, action, runtimeKind, limit, offset, cancellationToken);
        }

        public Task<CreateConnectedDeviceEnrollmentResponse> CreateEnrollmentAsync(CreateConnectedDeviceEnrollmentRequest request, CancellationToken cancellationToken = default)
        {
            return _client.CreateEnrollmentAsync(request, cancellationToken);
        }

        public Task<IReadOnlyList<ConnectedDeviceEnrollment>> ListEnrollmentsAsync(int limit = 8, CancellationToken cancellationToken = default)
        {
            return _client.ListEnrollmentsAsync(limit, cancellationToken);
        }

        public Task<ConnectedDeviceEnrollment> RevokeEnrollmentAsync(string enrollmentId, CancellationToken cancellationToken = default)
        {
            return _client.RevokeEnrollmentAsync(enrollmentId, cancellationToken);
        }

        public Task<RotateConnectedDeviceCredentialResponse> RotateDeviceCredentialAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            return _client.RotateDeviceCredentialAsync(deviceId, cancellationToken);
        }

        public Task<IReadOnlyList<ConnectedDeviceRuntime>> ListDeviceRuntimesAsync(CancellationToken cancellationToken = default)
        {
            return _client.ListDeviceRuntimesAsync(cancellationToken);
        }

        public Task<IReadOnlyList<ConnectedDeviceEventRule>> ListEventRulesAsync(int limit = 100, CancellationToken cancellationToken = default)
        {
            return _client.ListEventRulesAsync(limit, cancellationToken);
        }

        public Task<ConnectedDeviceEventRule> CreateEventRuleAsync(CreateConnectedDeviceEventRuleRequest request, CancellationToken cancellationToken = default)
        {
            return _client.CreateEventRuleAsync(request, cancellationToken);
        }

        public Task<ConnectedDeviceEventRule> UpdateEventRuleAsync(string ruleId, UpdateConnectedDeviceEventRuleRequest request, CancellationToken cancellationToken = default)
        {
            return _client.UpdateEventRuleAsync(ruleId, request, cancellationToken);
        }

        public Task DeleteEventRuleAsync(string ruleId, CancellationToken cancellationToken = default)
        {
            return _client.DeleteEventRuleAsync(ruleId, cancellationToken);
        }

        public Task<LocalAgentSession> CreateLocalAgentSessionAsync(string label, CancellationToken cancellationToken = default)
        {
            return _client.CreateLocalAgentSessionAsync(new CreateLocalAgentSessionRequest
            {
                Label = label,
            }, cancellationToken);
        }
    }
}
