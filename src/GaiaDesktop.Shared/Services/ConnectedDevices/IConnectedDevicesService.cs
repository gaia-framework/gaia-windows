using Gaia.Sdk.Contracts.Models.ConnectedDevices;

namespace GaiaDesktop.Shared.Services.ConnectedDevices
{
    public interface IConnectedDevicesService
    {
        Task<IReadOnlyList<ConnectedDevice>> ListDevicesAsync(CancellationToken cancellationToken = default);
        Task<ConnectedDevice> DisconnectDeviceAsync(string deviceId, CancellationToken cancellationToken = default);
        Task<ConnectedDevice> RevokeDeviceAsync(string deviceId, CancellationToken cancellationToken = default);
        Task DeleteDeviceAsync(string deviceId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceActionAudit>> ListAuditAsync(string deviceId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceEvent>> ListEventsAsync(string deviceId, int limit = 3, int offset = 0, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceEvent>> ListFleetEventsAsync(string? deviceId = null, string? eventType = null, string? severity = null, bool? hasMedia = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceEvent>> ListFleetEventsAsync(DateTimeOffset? fromTime, DateTimeOffset? beforeTime, string? deviceId = null, string? eventType = null, string? severity = null, bool? hasMedia = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListCommandsAsync(string? deviceId = null, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListCommandsAsync(DateTimeOffset? fromTime, DateTimeOffset? beforeTime, string? deviceId = null, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListDeviceCommandsAsync(string deviceId, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default);
        Task<CreateConnectedDeviceEnrollmentResponse> CreateEnrollmentAsync(CreateConnectedDeviceEnrollmentRequest request, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceEnrollment>> ListEnrollmentsAsync(int limit = 8, CancellationToken cancellationToken = default);
        Task<ConnectedDeviceEnrollment> RevokeEnrollmentAsync(string enrollmentId, CancellationToken cancellationToken = default);
        Task<RotateConnectedDeviceCredentialResponse> RotateDeviceCredentialAsync(string deviceId, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceRuntime>> ListDeviceRuntimesAsync(CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ConnectedDeviceEventRule>> ListEventRulesAsync(int limit = 100, CancellationToken cancellationToken = default);
        Task<ConnectedDeviceEventRule> CreateEventRuleAsync(CreateConnectedDeviceEventRuleRequest request, CancellationToken cancellationToken = default);
        Task<ConnectedDeviceEventRule> UpdateEventRuleAsync(string ruleId, UpdateConnectedDeviceEventRuleRequest request, CancellationToken cancellationToken = default);
        Task DeleteEventRuleAsync(string ruleId, CancellationToken cancellationToken = default);
        Task<LocalAgentSession> CreateLocalAgentSessionAsync(string label, CancellationToken cancellationToken = default);
    }
}
