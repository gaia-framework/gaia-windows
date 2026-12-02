using Gaia.Sdk.Protocol;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Core;

namespace Gaia.Sdk.Runs;

public sealed record PolledRun(CreateRunResponseDto Created, RunDto Final, RunResultResponseDto? Result);
public sealed record StreamedRun(CreateRunResponseDto Created, RunEvent? TerminalEvent, RunResultResponseDto? Result);
public sealed record RunEvent(string Name, int? Sequence, JsonElement? Data);

public static class RunWorkflows
{
    public static async Task<RunDto> PollRunUntilTerminalAsync(this IRunsClient client, string runId,
        TimeSpan? interval = null, TimeSpan? timeout = null, Func<RunDto, Task>? onPoll = null,
        CancellationToken cancellationToken = default)
    {
        var delay = interval ?? TimeSpan.FromSeconds(2);
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout.HasValue) deadline.CancelAfter(timeout.Value);
        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                var run = await client.GetRunAsync(runId, deadline.Token);
                if (onPoll != null) await onPoll(run);
                if (run.Status is "completed" or "failed" or "cancelled") return run;
                await Task.Delay(delay, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Timed out waiting for run {runId}.");
        }
    }

    public static async Task<PolledRun> CreateAndPollResultAsync(this IRunsClient client, CreateRunRequestDto request,
        TimeSpan? interval = null, TimeSpan? timeout = null, Func<RunDto, Task>? onPoll = null,
        CancellationToken cancellationToken = default)
    {
        var created = await client.CreateRunAsync(request, cancellationToken);
        var final = await client.PollRunUntilTerminalAsync(created.RunId, interval, timeout, onPoll, cancellationToken);
        var result = final.Status == "completed" ? await client.GetRunResultAsync(created.RunId, cancellationToken) : null;
        return new(created, final, result);
    }

    public static async IAsyncEnumerable<RunEvent> StreamRunEventsAsync(this IRunsClient client, string runId,
        int? afterSequence = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var block in client.StreamRunEventBlocksAsync(runId, afterSequence, cancellationToken))
        {
            var item = ServerEvent.Parse(block);
            if (string.IsNullOrEmpty(item.Name)) continue;
            JsonElement? json = null;
            if (item.Data.Length > 0)
            {
                var raw = item.Data;
                try { json = JsonElement.Parse(raw); }
                catch (JsonException) { json = JsonSerializer.SerializeToElement(new { raw }); }
            }
            yield return new(item.Name, item.Sequence is >= 0 and <= int.MaxValue ? (int)item.Sequence : null, json);
            if (IsTerminal(item.Name)) yield break;
        }
    }

    public static async Task<StreamedRun> CreateAndStreamResultAsync(this IRunsClient client, CreateRunRequestDto request,
        Func<RunEvent, Task>? onEvent = null, CancellationToken cancellationToken = default)
    {
        var created = await client.CreateRunAsync(request, cancellationToken);
        RunEvent? terminal = null;
        await foreach (var item in client.StreamRunEventsAsync(created.RunId, cancellationToken: cancellationToken))
        {
            if (onEvent != null) await onEvent(item);
            if (IsTerminal(item.Name)) terminal = item;
        }

        RunResultResponseDto? result = null;
        if (terminal?.Name == "run.completed")
        {
            if (terminal.Data is { ValueKind: JsonValueKind.Object } data && data.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.Object && message.TryGetProperty("content", out var content)
                && content.ValueKind == JsonValueKind.Array)
                result = new() { RunId = created.RunId, Status = "completed", Message = message.Deserialize<ChatMessageDto>(GaiaJson.Options) };
            else
                result = await client.GetRunResultAsync(created.RunId, cancellationToken);
        }
        return new(created, terminal, result);
    }

    private static bool IsTerminal(string name) => name is "run.completed" or "run.cancelled" or "run.failed" or "error";
}
