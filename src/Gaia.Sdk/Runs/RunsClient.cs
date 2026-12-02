using System.Net.Http.Json;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Chat;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Runs;

public sealed class RunsClient : GaiaApiClient, IRunsClient
{
    public RunsClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler) : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public Task<IReadOnlyList<RunDto>> ListRunsAsync(string conversationId, int limit = 50, CancellationToken cancellationToken = default)
        => ListRunsAsync(conversationId, limit, activeOnly: false, cancellationToken);

    public Task<IReadOnlyList<RunDto>> ListSubagentParentRunsAsync(string conversationId, int limit, CancellationToken cancellationToken = default)
        => ListFilteredAsync(conversationId, limit, "&hasSubagents=true", cancellationToken);

    public Task<IReadOnlyList<RunDto>> ListRunsAsync(string conversationId, int limit, bool activeOnly, CancellationToken cancellationToken = default)
        => ListFilteredAsync(conversationId, limit, activeOnly ? "&activeOnly=true" : "", cancellationToken);

    private async Task<IReadOnlyList<RunDto>> ListFilteredAsync(string conversationId, int limit, string activeFilter, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);

        if (limit is < 1 or > 200)
            throw new ArgumentOutOfRangeException(nameof(limit));

        var response = await GetJsonAsync<RunListResponse>($"/runs?conversationId={Uri.EscapeDataString(conversationId)}&limit={limit}{activeFilter}", cancellationToken);

        return response.Runs;
    }

    private sealed class RunListResponse
    {
        [JsonPropertyName("runs")]
        public List<RunDto> Runs { get; set; } = [];
    }

    public async Task<CreateRunResponseDto> CreateRunAsync(CreateRunRequestDto request, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(token =>
        {
            var message = CreateJsonRequest(HttpMethod.Post, "/runs", request, token);
            message.Headers.Add("X-GAIA-Capabilities", "subagents");
            return message;
        }, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CreateRunResponseDto>(GaiaJson.Options, cancellationToken)
            ?? throw new InvalidOperationException("The Run response was empty.");
    }

    public Task<RunDto> GetRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<RunDto>($"/runs/{Uri.EscapeDataString(runId)}", cancellationToken);
    }

    public Task<RunResultResponseDto> GetRunResultAsync(string runId, CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<RunResultResponseDto>($"/runs/{Uri.EscapeDataString(runId)}/result", cancellationToken);
    }

    public Task<RunRecoveryResponseDto> GetRunRecoveryAsync(string runId, CancellationToken cancellationToken = default)
    {
        return GetJsonAsync<RunRecoveryResponseDto>($"/runs/{Uri.EscapeDataString(runId)}/recovery", cancellationToken);
    }

    public Task ApproveRunApprovalAsync(string runId, string approvalRequestId, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Post, $"/runs/{Uri.EscapeDataString(runId)}/approvals/{Uri.EscapeDataString(approvalRequestId)}/approve", null, cancellationToken);
    }

    public Task RejectRunApprovalAsync(string runId, string approvalRequestId, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Post, $"/runs/{Uri.EscapeDataString(runId)}/approvals/{Uri.EscapeDataString(approvalRequestId)}/reject", null, cancellationToken);
    }

    public async Task AnswerVoiceClarificationAsync(
        VoiceClarificationContextDto context,
        string text,
        string commandId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);

        if (!context.IsValid)
            throw new ArgumentException("The clarification is incomplete.", nameof(context));

        var response = await SendJsonAsync<ClarificationAcknowledgment>(HttpMethod.Post, $"/voice/sessions/{Uri.EscapeDataString(context.SessionId)}/tasks/{Uri.EscapeDataString(context.TaskId)}/clarifications", new { holdId = context.HoldId, text, commandId }, cancellationToken);

        if (response.Status != "accepted")
            throw new InvalidDataException("Clarification acknowledgment is uncertain.");
    }

    private sealed class ClarificationAcknowledgment
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = "";
    }

    public Task<RunExecutionStatusDto> GetRunExecutionStatusAsync(string runId, CancellationToken cancellationToken = default)
        => GetJsonAsync<RunExecutionStatusDto>($"/runs/{Uri.EscapeDataString(runId)}/execution", cancellationToken);

    public Task<RunPolicyRevisionDto> ExtendExecutionPolicyAsync(string runId, RunPolicyExtensionDto extension, CancellationToken cancellationToken = default)
        => SendJsonAsync<RunPolicyRevisionDto>(HttpMethod.Post, $"/runs/{Uri.EscapeDataString(runId)}/execution/extend", extension, cancellationToken);

    public Task<System.Text.Json.JsonElement> ExtendSharedBudgetAsync(string runId, RunPolicyExtensionDto extension, CancellationToken cancellationToken = default)
        => SendJsonAsync<System.Text.Json.JsonElement>(HttpMethod.Post, $"/runs/{Uri.EscapeDataString(runId)}/budget/extend", extension, cancellationToken);

    public Task ResumeInterruptedRunAsync(string runId, CancellationToken cancellationToken = default)
        => SendForSuccessAsync(HttpMethod.Post, $"/runs/{Uri.EscapeDataString(runId)}/resume", null, cancellationToken);

    public Task CancelRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        return SendForSuccessAsync(HttpMethod.Post, $"/runs/{Uri.EscapeDataString(runId)}/cancel", null, cancellationToken);
    }

    public async IAsyncEnumerable<string> StreamRunEventBlocksAsync(
        string runId,
        int? afterSequence = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var path = afterSequence.HasValue ? $"/runs/{Uri.EscapeDataString(runId)}/events?after={afterSequence.Value}" : $"/runs/{Uri.EscapeDataString(runId)}/events";
        using var response = await SendAsync(token =>
        {
            var request = CreateJsonRequest(HttpMethod.Get, path, null, token);
            request.Headers.Accept.ParseAdd("text/event-stream");

            return request;
        }, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var rawEvent = new System.Text.StringBuilder();

        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken);

            if (line == null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                if (rawEvent.Length > 0)
                {
                    yield return rawEvent.ToString();
                    rawEvent.Clear();
                }

                continue;
            }

            rawEvent.AppendLine(line);
        }

        if (rawEvent.Length > 0)
        {
            yield return rawEvent.ToString();
        }
    }
}
