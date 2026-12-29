namespace GaiaDesktop.Shared.Services.Voice;

/// <summary>One response to a completed prompt. Never consume saved captions or a partial "yes".</summary>
public sealed class InsightBriefingRequest(int count, TimeProvider clock)
{
    private static readonly string[] Approvals = ["read my briefing", "read my briefing please", "yes, go ahead",
        "yes go ahead", "yeah, go ahead", "yeah go ahead", "yes, read my briefing", "yes read my briefing"];
    private static readonly string[] Declines = ["no", "no thanks", "no, thanks", "not now"];
    private static readonly TimeSpan QuietWindow = TimeSpan.FromSeconds(2);
    private readonly object gate = new();
    private readonly TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool microphoneActive;
    private string? caller;
    private string? assistant;
    private int revision;
    private int assistantRevision;
    private string transcript = "";
    private bool? candidate;
    private long? turnBoundary;
    private long? lastActivity;

    public int Count { get; } = count;

    public bool Answer(bool accept)
    {
        lock (gate)
            return answer.TrySetResult(accept);
    }

    private bool Cancel()
    {
        answer.TrySetCanceled();
        return false;
    }

    public bool MicrophoneActivity()
    {
        lock (gate)
        {
            if (answer.Task.IsCompleted || turnBoundary.HasValue)
                return Cancel();

            microphoneActive = true;
            return true;
        }
    }

    public bool Observe(string speaker, string id, int version, string text, bool added)
    {
        lock (gate)
        {
            if (!microphoneActive || string.IsNullOrWhiteSpace(id) || answer.Task.IsCompleted)
                return Cancel();

            return speaker switch
            {
                "user" => CallerTurn(id, version, text, added),
                "assistant" => AssistantTurn(id, version, added),
                _ => Cancel()
            };
        }
    }

    private bool CallerTurn(string id, int version, string text, bool added)
    {
        // A provider can finish transcribing the same utterance just after the assistant starts.
        if (version <= revision || (caller == null ? !added : caller != id || added) ||
            (turnBoundary.HasValue && clock.GetElapsedTime(turnBoundary.Value) >= QuietWindow))
            return Cancel();

        var next = text.Trim().TrimEnd('.', '!').ToLowerInvariant();
        if (next.Length == 0 || !next.StartsWith(transcript, StringComparison.Ordinal) ||
            !Approvals.Concat(Declines).Any(phrase => phrase.StartsWith(next, StringComparison.Ordinal)))
            return Cancel();

        caller = id;
        revision = version;
        transcript = next;
        if (Approvals.Contains(next))
            candidate = true;
        else if (Declines.Contains(next))
            candidate = false;
        else
            candidate = null;
        lastActivity = clock.GetTimestamp();
        return true;
    }

    private bool AssistantTurn(string id, int version, bool added)
    {
        if (version <= assistantRevision || (assistant == null ? !added : assistant != id || added))
            return Cancel();

        assistant = id;
        assistantRevision = version;
        return MarkBoundary();
    }

    private bool MarkBoundary()
    {
        if (answer.Task.IsCompleted || caller == null)
            return Cancel();

        lastActivity = clock.GetTimestamp();
        turnBoundary ??= lastActivity;
        return true;
    }

    public bool AssistantAudio()
    {
        lock (gate)
            return MarkBoundary();
    }

    public async Task<bool> WaitForAnswerAsync(Func<bool> playbackBusy, CancellationToken token)
    {
        while (!answer.Task.IsCompleted)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), clock, token);
            var busy = playbackBusy();
            lock (gate)
            {
                if (busy)
                    lastActivity = clock.GetTimestamp();
                else if (assistant != null && lastActivity.HasValue && clock.GetElapsedTime(lastActivity.Value) >= QuietWindow)
                {
                    if (candidate.HasValue)
                        answer.TrySetResult(candidate.Value);
                    else
                        Cancel();
                }
            }
        }

        token.ThrowIfCancellationRequested();
        return await answer.Task;
    }
}
