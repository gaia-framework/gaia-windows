using System.Net;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Subagents;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Subagents;

public sealed class AgentTeamsClient(HttpClient httpClient, IGaiaEndpointProvider endpointProvider,
    IGaiaTokenProvider tokenProvider, IGaiaAuthRefreshHandler refreshHandler)
    : GaiaApiClient(httpClient, endpointProvider, tokenProvider, refreshHandler), IAgentTeamsClient
{
    private const string Presets = "/agent-teams";

    public async Task<TeamCapabilities?> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await SendScopedAsync<TeamCapabilities>(HttpMethod.Get, Presets, null, cancellationToken);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task<TeamPreset> CreatePresetAsync(string name, IReadOnlyList<TeamRole> roles, string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        WriteAsync<TeamPreset>(HttpMethod.Post, Presets, new { name, roles = TemplateRoles(roles) }, idempotencyKey, cancellationToken);

    public Task<TeamPreset> CreateTemplateAsync(TeamPreset preset, string idempotencyKey, CancellationToken cancellationToken = default) =>
        WriteAsync<TeamPreset>(HttpMethod.Post, Presets, PresetBody(preset, false), idempotencyKey, cancellationToken);

    public Task<TeamPreset> UpdatePresetAsync(TeamPreset preset, string idempotencyKey, CancellationToken cancellationToken = default) =>
        WriteAsync<TeamPreset>(HttpMethod.Put, $"{Presets}/{Segment(preset.Id)}",
            PresetBody(preset, true), idempotencyKey, cancellationToken);

    public Task DeletePresetAsync(string presetId, int expectedRevision, string idempotencyKey, CancellationToken cancellationToken = default) =>
        MutateAsync(HttpMethod.Delete, $"{Presets}/{Segment(presetId)}?expectedRevision={expectedRevision}", null, idempotencyKey, cancellationToken);

    public Task<TeamBoard> GetBoardAsync(string parentRunId, CancellationToken cancellationToken = default) =>
        SendScopedAsync<TeamBoard>(HttpMethod.Get, Board(parentRunId), null, cancellationToken);

    public Task<TeamTask> GetTaskAsync(string parentRunId, string key, CancellationToken cancellationToken = default) =>
        SendScopedAsync<TeamTask>(HttpMethod.Get, Work(parentRunId, key), null, cancellationToken);

    public Task<TeamEvents> GetEventsAsync(string parentRunId, int after = 0, int limit = 50, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(after);
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));

        return SendScopedAsync<TeamEvents>(HttpMethod.Get, $"{Board(parentRunId)}/events?after={after}&limit={limit}", null, cancellationToken);
    }

    public Task<TeamBoard> PlanAsync(string parentRunId, TeamPlan plan, string idempotencyKey, CancellationToken cancellationToken = default) =>
        WriteAsync<TeamBoard>(HttpMethod.Post, Board(parentRunId), plan with { Roles = BoardRoles(plan.Roles) }, idempotencyKey, cancellationToken);

    public Task<TeamBoard> EditAsync(string parentRunId, TeamEdit edit, string idempotencyKey, CancellationToken cancellationToken = default) =>
        WriteAsync<TeamBoard>(HttpMethod.Post, $"{Board(parentRunId)}/edits", edit with { Roles = edit.Roles == null ? null : BoardRoles(edit.Roles) }, idempotencyKey, cancellationToken);

    public Task<TeamAssignmentReceipt> AssignAsync(string parentRunId, string key, TeamAssignment assignment,
        string idempotencyKey, CancellationToken cancellationToken = default) =>
        WriteAsync<TeamAssignmentReceipt>(HttpMethod.Post, $"{Work(parentRunId, key)}/attempts", assignment, idempotencyKey, cancellationToken);

    public Task<TeamBoard> DecideAsync(string parentRunId, string key, TeamDecision decision,
        string idempotencyKey, CancellationToken cancellationToken = default) =>
        WriteAsync<TeamBoard>(HttpMethod.Post, $"{Work(parentRunId, key)}/decisions", decision, idempotencyKey, cancellationToken);

    private static System.Text.Json.Nodes.JsonObject PresetBody(TeamPreset preset, bool replacing)
    {
        var payload = JsonSerializer.SerializeToNode(preset with
        {
            Roles = preset.Roles.Select(role => role with { SubagentId = null, BindingRevision = null }).ToArray()
        }, GaiaJson.Options)!.AsObject();
        payload.Remove("id");
        payload.Remove("revision");
        payload.Remove("expectedRevision");
        if (replacing) payload["expectedRevision"] = preset.Revision;
        return payload;
    }

    // Routing policy is owner-configured on the saved template. Board updates never set it.
    private static TeamRole[] BoardRoles(IEnumerable<TeamRole> roles) =>
        roles.Select(role => role with { FallbackModels = null }).ToArray();

    private static IEnumerable<object> TemplateRoles(IEnumerable<TeamRole> roles) =>
        roles.Select(role => new { role.Key, role.Name, role.AssistantId, role.FallbackModels });

    private static string Board(string id) => $"/runs/{Segment(id)}/team";

    private static string Work(string id, string key) => $"{Board(id)}/tasks/{Segment(key)}";

    private static string Segment(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id is "." or "..") throw new ArgumentException("Invalid resource identifier.", nameof(id));

        return Uri.EscapeDataString(id);
    }

    private async Task<T> WriteAsync<T>(HttpMethod method, string path, object body, string key, CancellationToken token)
    {
        var result = await MutateAsync(method, path, body, key, token);
        return JsonSerializer.Deserialize<T>(result, GaiaJson.Options) ?? throw new JsonException("Missing team response.");
    }

    private async Task<string> MutateAsync(HttpMethod method, string path, object? body, string key, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var scope = CurrentScope;
        var frozen = body == null ? null : (object)JsonSerializer.SerializeToElement(body, GaiaJson.Options);
        using var response = await SendAsync(bearer =>
        {
            if (scope != CurrentScope) throw new OperationCanceledException("The GAIA session changed.", token);

            var request = CreateJsonRequest(method, path, frozen, bearer);
            request.Headers.Add("Idempotency-Key", key);
            return request;
        }, token);
        var result = await response.Content.ReadAsStringAsync(token);
        if (scope != CurrentScope) throw new OperationCanceledException("The GAIA session changed.", token);

        return result;
    }
}
