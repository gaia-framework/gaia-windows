using System.Text.Json;
using Gaia.Sdk.Contracts.Services.Voice;
using GaiaDesktop.Shared.Services.Audio;

namespace GaiaDesktop.Shared.ViewModels.Voice;

/// <summary>One call's playback receipts. The server owns the explanation and any user-directed
/// continuation. This class never sends text, executes a tool or replays a decision.</summary>
internal sealed class RealtimePlayback(TimeSpan? timeout = null)
{
    private readonly Lock gate = new();
    private readonly HashSet<string> continuations = new(StringComparer.Ordinal);
    private readonly HashSet<string> retired = new(StringComparer.Ordinal);
    private string? response;
    private bool interrupted;
    private bool receivedAudio;
    private bool queuedAudio;
    private bool completedTool;
    private bool completedResponse;
    private CancellationTokenSource? pending;
    private int generation;

    public void Reset()
    {
        lock (gate)
        {
            generation++;
            pending?.Cancel();
            response = null;
            interrupted = false;
            receivedAudio = false;
            queuedAudio = false;
            completedTool = false;
            completedResponse = false;
            continuations.Clear();
            retired.Clear();
        }
    }

    public void Interrupt()
    {
        lock (gate)
            InterruptOutput();
    }

    private void InterruptOutput()
    {
        Retire();
        queuedAudio = false;
        interrupted = true;
    }

    public bool Accept(string? type, JsonElement data) => Accept(type, data, out _);

    public bool Accept(string? type, JsonElement data, out bool clearOutput)
    {
        clearOutput = false;
        if (type is not ("response.created" or "response.done" or "response.output_audio.delta" or
            "response.output_audio_transcript.delta" or "input_audio_buffer.speech_started" or
            "realtime.response.continuation.waiting_for_playback"))
            return true;

        var id = Read(data, "response_id") ?? Read(data, "responseId");
        if (data.TryGetProperty("response", out var nested) && nested.ValueKind == JsonValueKind.Object)
            id ??= Read(nested, "id");

        lock (gate)
        {
            if (id != null && retired.Contains(id))
                return false;

            if (type == "realtime.response.continuation.waiting_for_playback")
                return CanWait(data);

            if (type == "input_audio_buffer.speech_started")
            {
                if (id != null && response != null && id != response)
                    return false;

                response ??= id;
                InterruptOutput();
                clearOutput = true;
                return true;
            }

            if (type == "response.done")
                return FinishResponse(id, nested, out clearOutput);

            if (type == "response.created" || id != null && response != null && id != response)
            {
                if (response != id || id == null)
                    Retire();
                interrupted = false;
            }

            // Some providers send audio without response.created. Keep their native playback
            // behavior, but never confirm an interrupted, unidentified turn as complete.
            response ??= id;
            if (id != null)
                interrupted = false;
            if (type == "response.output_audio.delta" && !string.IsNullOrWhiteSpace(Read(data, "delta")))
            {
                receivedAudio = true;
                queuedAudio = true;
            }

            return true;
        }
    }

    private bool FinishResponse(string? id, JsonElement data, out bool clearOutput)
    {
        clearOutput = false;
        if (interrupted)
            return false;

        var status = data.ValueKind == JsonValueKind.Object ? Read(data, "status") : null;
        var toolOnly = id != null && status == "completed" && IsToolOnly(data);
        if (id != null && response != null && response != id)
        {
            // Some providers omit response.created for a silent tool response. It
            // may follow a completed reply but cannot replace an active waiter.
            if (!completedResponse || !toolOnly || pending != null)
                return false;

            Retire();
        }

        response ??= id;
        if (status is "cancelled" or "failed")
        {
            InterruptOutput();
            clearOutput = true;
            return false;
        }

        completedResponse = status == "completed";
        completedTool = toolOnly;
        return true;
    }

    private static bool IsToolOnly(JsonElement response) =>
        response.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array &&
        output.GetArrayLength() > 0 && output.EnumerateArray().All(item =>
            item.ValueKind == JsonValueKind.Object && Read(item, "type") == "function_call" &&
            Read(item, "status") == "completed");

    private bool CanWait(JsonElement data)
    {
        var owner = Read(data, "responseId") ?? Read(data, "response_id");
        if (interrupted || owner != null && (retired.Contains(owner) || response != null && owner != response))
            return false;

        return receivedAudio || Read(data, "reason") switch
        {
            "tool_outputs_ready" => completedTool && owner != null && owner == response,
            "approval_decision_cue" => owner == null,
            _ => false
        };
    }

    public Task WaitAsync(JsonElement data, IRealtimeVoiceSession session, IAudioSessionService audio,
        VoiceFailureDiagnostics diagnostics, CancellationToken lifetime)
    {
        var id = Read(data, "continuationId");
        lock (gate)
        {
            if (string.IsNullOrWhiteSpace(id) || !CanWait(data) || !session.IsOpen ||
                lifetime.IsCancellationRequested || !continuations.Add(id))
                return Task.CompletedTask;

            pending?.Cancel();
            pending = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            // The server retires a playback waiter after 35 seconds.
            pending.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
            var cancelSupported = data.TryGetProperty("playbackCancellation", out var flag) && flag.ValueKind == JsonValueKind.True;
            // A silent response can still follow a previous response with undrained audio.
            return ReportAsync(id, session, queuedAudio ? audio : null, pending, diagnostics, generation, cancelSupported, lifetime);
        }
    }

    private async Task ReportAsync(string id, IRealtimeVoiceSession session, IAudioSessionService? audio,
        CancellationTokenSource wait, VoiceFailureDiagnostics diagnostics, int call, bool cancelSupported, CancellationToken lifetime)
    {
        var reporting = false;
        try
        {
            // Always release the receive loop, even for an already drained player.
            await Task.Yield();
            wait.Token.ThrowIfCancellationRequested();
            if (audio != null)
                await audio.WaitForPlaybackCompletionAsync(wait.Token).WaitAsync(wait.Token);
            Task send;
            lock (gate)
            {
                wait.Token.ThrowIfCancellationRequested();
                if (pending != wait || !session.IsOpen || generation != call || (audio == null && queuedAudio))
                    return;

                queuedAudio = false;
                reporting = true;
                send = session.SendPlaybackCompletedAsync(id, lifetime);
            }

            await send;
        }
        catch (OperationCanceledException)
        {
            // Clear and timeout cancel a pending continuation. Never send both outcomes.
        }
        catch (Exception error)
        {
            if (!wait.IsCancellationRequested)
                diagnostics.Report(VoiceFailureComponent.Playback, error);
        }
        finally
        {
            lock (gate)
            {
                if (pending == wait)
                {
                    pending = null;
                    // A timeout or failed drain cannot become a receipt for a later
                    // continuation on this turn. Never retire a newer response here.
                    if (!reporting && generation == call)
                    {
                        Retire();
                        interrupted = true;
                    }
                }
            }

            if (!reporting && cancelSupported)
                await CancelAsync(id, session, diagnostics, call, lifetime);

            wait.Dispose();
        }
    }

    private async Task CancelAsync(string id, IRealtimeVoiceSession session, VoiceFailureDiagnostics diagnostics,
        int call, CancellationToken lifetime)
    {
        try
        {
            Task send;
            lock (gate)
            {
                if (generation != call || !session.IsOpen || lifetime.IsCancellationRequested)
                    return;

                send = session.SendPlaybackCancelledAsync(id, lifetime);
            }

            await send;
        }
        catch (Exception error)
        {
            if (!lifetime.IsCancellationRequested)
                diagnostics.Report(VoiceFailureComponent.Playback, error);
        }
    }

    private void Retire()
    {
        pending?.Cancel();
        pending = null;
        if (response != null)
            retired.Add(response);

        response = null;
        receivedAudio = false;
        completedTool = false;
        completedResponse = false;
    }

    private static string? Read(JsonElement data, string key) =>
        data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
