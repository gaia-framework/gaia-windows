using System.Net.Http.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Subagents;

namespace Gaia.Sdk.Subagents;

public sealed class SubagentsClient(HttpClient httpClient, IGaiaEndpointProvider endpointProvider,
    IGaiaTokenProvider tokenProvider, IGaiaAuthRefreshHandler refreshHandler)
    : GaiaApiClient(httpClient, endpointProvider, tokenProvider, refreshHandler), ISubagentsClient
{
    // ECMAScript String.trim: unlike String.Trim, this includes BOM and excludes NEL.
    private static readonly char[] NameWhitespace = "\u0009\u000A\u000B\u000C\u000D\u0020\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000\uFEFF".ToCharArray();

    public Task<SubagentDto> SpawnAsync(string parentRunId, SpawnSubagentRequest request, string idempotencyKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Name);
        var name = request.Name.Trim(NameWhitespace);
        if (name.Length is < 1 or > 80 || name.Any(character => char.IsControl(character) || character is '\u2028' or '\u2029'))
            throw new ArgumentException("A subagent name must contain 1–80 UTF-16 code units without control characters or line separators.", nameof(request));
        var normalized = new SpawnSubagentRequest { Name = name, Task = request.Task, AssistantId = request.AssistantId };
        return SendMutationAsync<SubagentDto>($"/runs/{Encode(parentRunId)}/subagents", normalized, idempotencyKey, cancellationToken);
    }

    public Task<SubagentListResponse> ListAsync(string parentRunId, string? cursor = null, int limit = 100, CancellationToken cancellationToken = default) =>
        GetJsonAsync<SubagentListResponse>($"/runs/{Encode(parentRunId)}/subagents{Query(cursor, limit)}", cancellationToken);

    public Task<SubagentDto> GetAsync(string subagentId, CancellationToken cancellationToken = default) =>
        GetJsonAsync<SubagentDto>($"/subagents/{Encode(subagentId)}", cancellationToken);

    public Task<RunDto> CreateRunAsync(string subagentId, SubagentRunRequest request, string idempotencyKey, CancellationToken cancellationToken = default) =>
        SendMutationAsync<RunDto>($"/subagents/{Encode(subagentId)}/runs", request, idempotencyKey, cancellationToken);

    public Task<SubagentRunsResponse> ListRunsAsync(string subagentId, string? cursor = null, int limit = 100, CancellationToken cancellationToken = default) =>
        GetJsonAsync<SubagentRunsResponse>($"/subagents/{Encode(subagentId)}/runs{Query(cursor, limit)}", cancellationToken);

    public Task<SubagentDto> CloseAsync(string subagentId, CancellationToken cancellationToken = default) =>
        SendJsonAsync<SubagentDto>(HttpMethod.Post, $"/subagents/{Encode(subagentId)}/close", null, cancellationToken);

    private async Task<T> SendMutationAsync<T>(string path, object body, string idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        // The request factory also runs during token refresh; retain the original operation key.
        using var response = await SendAsync(token =>
        {
            var request = CreateJsonRequest(HttpMethod.Post, path, body, token);
            request.Headers.Add("Idempotency-Key", idempotencyKey);
            return request;
        }, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(GaiaJson.Options, cancellationToken)
            ?? throw new InvalidOperationException("The subagent response was empty.");
    }

    private static string Encode(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Uri.EscapeDataString(id);
    }

    private static string Query(string? cursor, int limit)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        return $"?limit={limit}" + (string.IsNullOrEmpty(cursor) ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
    }
}
