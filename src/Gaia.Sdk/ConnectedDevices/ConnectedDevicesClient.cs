using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gaia.Sdk.ConnectedDevices;

public sealed class ConnectedDevicesClient : GaiaApiClient, IConnectedDevicesClient
{
    public ConnectedDevicesClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public async Task<IReadOnlyList<ConnectedDevice>> ListDevicesAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetJsonOrDefaultAsync<ConnectedDevicesListResponse>("/connected-devices", cancellationToken);
        return response?.Devices ?? new List<ConnectedDevice>();
    }

    public Task<ConnectedDevice> DisconnectDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<ConnectedDevice>(HttpMethod.Post, $"/connected-devices/{Uri.EscapeDataString(deviceId)}/disconnect", null, cancellationToken);
    }

    public Task<ConnectedDevice> RevokeDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<ConnectedDevice>(HttpMethod.Post, $"/connected-devices/{Uri.EscapeDataString(deviceId)}/revoke", null, cancellationToken);
    }

    public Task DeleteDeviceAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Delete, $"/connected-devices/{Uri.EscapeDataString(deviceId)}", null, cancellationToken);
    }

    public async Task<IReadOnlyList<ConnectedDeviceActionAudit>> ListAuditAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        var response = await GetJsonOrDefaultAsync<ConnectedDeviceAuditResponse>($"/connected-devices/{Uri.EscapeDataString(deviceId)}/audit", cancellationToken);
        return response?.Audit ?? new List<ConnectedDeviceActionAudit>();
    }

    public async Task<IReadOnlyList<ConnectedDeviceEvent>> ListEventsAsync(string deviceId, int limit = 3, int offset = 0, CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("limit", limit.ToString(CultureInfo.InvariantCulture)), ("offset", offset.ToString(CultureInfo.InvariantCulture)));
        var response = await GetJsonOrDefaultAsync<ConnectedDeviceEventsResponse>($"/connected-devices/{Uri.EscapeDataString(deviceId)}/events{query}", cancellationToken);
        return response?.Events ?? new List<ConnectedDeviceEvent>();
    }

    public Task<IReadOnlyList<ConnectedDeviceEvent>> ListFleetEventsAsync(string? deviceId = null, string? eventType = null, string? severity = null, bool? hasMedia = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
        => ListFleetEventsAsync(null, null, deviceId, eventType, severity, hasMedia, limit, offset, cancellationToken);

    public async Task<IReadOnlyList<ConnectedDeviceEvent>> ListFleetEventsAsync(DateTimeOffset? fromTime, DateTimeOffset? beforeTime, string? deviceId = null, string? eventType = null, string? severity = null, bool? hasMedia = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("from", fromTime?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)), ("to", beforeTime?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)), ("deviceId", deviceId), ("eventType", eventType), ("severity", severity), ("hasMedia", hasMedia?.ToString().ToLowerInvariant()), ("limit", limit.ToString(CultureInfo.InvariantCulture)), ("offset", offset.ToString(CultureInfo.InvariantCulture)));
        var response = await GetJsonOrDefaultAsync<ConnectedDeviceEventsResponse>($"/connected-devices/events{query}", cancellationToken);
        return response?.Events ?? new List<ConnectedDeviceEvent>();
    }

    public Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListCommandsAsync(string? deviceId = null, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
        => ListCommandsAsync(null, null, deviceId, status, action, runtimeKind, limit, offset, cancellationToken);

    public async Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListCommandsAsync(DateTimeOffset? fromTime, DateTimeOffset? beforeTime, string? deviceId = null, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("from", fromTime?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)), ("to", beforeTime?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)), ("deviceId", deviceId), ("status", status), ("action", action), ("runtimeKind", runtimeKind), ("limit", limit.ToString(CultureInfo.InvariantCulture)), ("offset", offset.ToString(CultureInfo.InvariantCulture)));
        var response = await GetJsonOrDefaultAsync<ConnectedDeviceCommandsResponse>($"/connected-devices/commands{query}", cancellationToken);
        return response?.Commands ?? new List<ConnectedDeviceCommandHistoryItem>();
    }

    public async Task<IReadOnlyList<ConnectedDeviceCommandHistoryItem>> ListDeviceCommandsAsync(string deviceId, string? status = null, string? action = null, string? runtimeKind = null, int limit = 50, int offset = 0, CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("status", status), ("action", action), ("runtimeKind", runtimeKind), ("limit", limit.ToString(CultureInfo.InvariantCulture)), ("offset", offset.ToString(CultureInfo.InvariantCulture)));
        var response = await GetJsonOrDefaultAsync<ConnectedDeviceCommandsResponse>($"/connected-devices/{Uri.EscapeDataString(deviceId)}/commands{query}", cancellationToken);
        return response?.Commands ?? new List<ConnectedDeviceCommandHistoryItem>();
    }

    public Task<CreateConnectedDeviceEnrollmentResponse> CreateEnrollmentAsync(CreateConnectedDeviceEnrollmentRequest request, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<CreateConnectedDeviceEnrollmentResponse>(HttpMethod.Post, "/connected-devices/enrollments", request, cancellationToken);
    }

    public async Task<IReadOnlyList<ConnectedDeviceEnrollment>> ListEnrollmentsAsync(int limit = 8, CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("limit", limit.ToString(CultureInfo.InvariantCulture)));
        var response = await GetJsonOrDefaultAsync<ConnectedDeviceEnrollmentsResponse>($"/connected-devices/enrollments{query}", cancellationToken);
        return response?.Enrollments ?? new List<ConnectedDeviceEnrollment>();
    }

    public async Task<ConnectedDeviceEnrollment> RevokeEnrollmentAsync(string enrollmentId, CancellationToken cancellationToken = default)
    {
        var response = await SendJsonAsync<ConnectedDeviceEnrollmentResponse>(HttpMethod.Post, $"/connected-devices/enrollments/{Uri.EscapeDataString(enrollmentId)}/revoke", null, cancellationToken);
        return response.Enrollment;
    }

    public Task<RotateConnectedDeviceCredentialResponse> RotateDeviceCredentialAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<RotateConnectedDeviceCredentialResponse>(HttpMethod.Post, $"/connected-devices/{Uri.EscapeDataString(deviceId)}/credentials/rotate", null, cancellationToken);
    }

    public async Task<IReadOnlyList<ConnectedDeviceRuntime>> ListDeviceRuntimesAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetJsonOrDefaultAsync<ConnectedDeviceRuntimesResponse>("/connected-devices/device-runtimes", cancellationToken);
        return response?.Runtimes ?? new List<ConnectedDeviceRuntime>();
    }

    public async Task<IReadOnlyList<ConnectedDeviceEventRule>> ListEventRulesAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        var query = BuildQuery(("limit", limit.ToString(CultureInfo.InvariantCulture)));
        var response = await GetJsonOrDefaultAsync<ConnectedDeviceEventRulesResponse>($"/connected-devices/event-rules{query}", cancellationToken);
        return response?.Rules ?? new List<ConnectedDeviceEventRule>();
    }

    public async Task<ConnectedDeviceEventRule> CreateEventRuleAsync(CreateConnectedDeviceEventRuleRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendJsonAsync<ConnectedDeviceEventRuleResponse>(HttpMethod.Post, "/connected-devices/event-rules", request, cancellationToken);
        return response.Rule;
    }

    public async Task<ConnectedDeviceEventRule> UpdateEventRuleAsync(string ruleId, UpdateConnectedDeviceEventRuleRequest request, CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.SerializeToNode(request, GaiaJson.Options)!.AsObject();
        if (request.DeviceIdSpecified && request.DeviceId == null) payload["deviceId"] = null;
        if (request.ConditionSpecified && request.Condition == null) payload["condition"] = null;
        var response = await SendJsonAsync<ConnectedDeviceEventRuleResponse>(HttpMethod.Patch, $"/connected-devices/event-rules/{Uri.EscapeDataString(ruleId)}", payload, cancellationToken);
        return response.Rule;
    }

    public Task DeleteEventRuleAsync(string ruleId, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Delete, $"/connected-devices/event-rules/{Uri.EscapeDataString(ruleId)}", null, cancellationToken);
    }

    public Task<LocalAgentSession> CreateLocalAgentSessionAsync(CreateLocalAgentSessionRequest request, CancellationToken cancellationToken = default)
    {
        return SendJsonAsync<LocalAgentSession>(HttpMethod.Post, "/sessions/local-agent", request, cancellationToken);
    }

    private static string BuildQuery(params (string Name, string? Value)[] values)
    {
        var parts = values
            .Where(value => !string.IsNullOrWhiteSpace(value.Value))
            .Select(value => $"{Uri.EscapeDataString(value.Name)}={Uri.EscapeDataString(value.Value!)}")
            .ToArray();
        return parts.Length == 0 ? string.Empty : $"?{string.Join("&", parts)}";
    }
}
