using System.Buffers;
using System.Buffers.Binary;
using System.Collections.ObjectModel;
using GaiaDesktop.Shared.ViewModels.Voice;

namespace GaiaDesktop.Shared.ViewModels.Companion;

/// <summary>One optional, cancellable direction stream per call or visible chat. Never blocks playback or chat.</summary>
public sealed class CompanionDirector(ICompanionDirectionService service) : IDisposable
{
    private const string AssistantRole = "assistant";
    private const string DialogueMode = "dialogue";

    private readonly List<CompanionPose> recent = [];
    private readonly HashSet<string> used = [];
    private CancellationTokenSource? pending;
    private string? run;
    private string? lastUser;
    private string? lastActivity;
    private string? speaking;
    private string? observed;
    private long lastRequest;
    private long changed;
    private int userRevision;
    private long? replyAt;
    private bool waitingForScene;
    private bool answering;
    private long lastSpoken;
    private LiveCallViewModel? monitored;
    private long audibleAt;
    private long taskChanged;
    private int clears;
    private int firstCaption;
    private bool started;
    private CompanionStep? previous;

    public int Interrupt { get; private set; }
    public int CueId { get; private set; }
    public string Phase { get; private set; } = "idle";
    public CompanionDirection? Direction { get; private set; }

    private void CancelPending()
    {
        var request = pending;
        pending = null;
        request?.Cancel();
    }

    public void Stop()
    {
        CancelPending();
        Direction = null;
        Interrupt++;
    }

    public void Suspend()
    {
        StopMonitoring();
        if (Direction != null || pending != null) Stop();
        started = false;
    }

    public static string? ToolActivity(string? status, string? function) => status switch
    {
        "requires_approval" => "approval",
        "executing" or "started" or "running" or "in_progress" =>
            function is "web_search" or "web_find" or "web_open" or "web_follow_link" ? "researching" : "tool",
        _ => null
    };

    public void Text(string id, bool waiting, string? tool, bool allowDialogue, CompanionPreferences preferences, long now)
    {
        Phase = waiting ? "attend" : "busy";
        if (run != id)
        {
            Stop();
            used.Clear();
            observed = null;
            changed = now;
            run = id;
        }

        if (waiting) used.Add(DialogueMode);
        var action = TextAction(waiting, tool, allowDialogue, now);
        if (action != observed)
        {
            observed = action;
            taskChanged = now;
        }

        if (action == null || !CanRequestText(waiting, action, now)) return;

        used.Add(action);
        var dialogue = action == DialogueMode;
        _ = RequestAsync(false, id, new
        {
            style = preferences.StyleName,
            previous,
            recent = recent.ToArray(),
            dialogue = dialogue ? true : (bool?)null,
            personalize = dialogue ? preferences.Personalize : (bool?)null,
            activity = dialogue ? null : action
        }, now);
    }

    private string? TextAction(bool waiting, string? tool, bool allowDialogue, long now)
    {
        if (waiting) return "approval";
        if (allowDialogue && !used.Contains(DialogueMode) && now - changed < 9500) return DialogueMode;
        return tool;
    }

    private bool CanRequestText(bool waiting, string action, long now)
    {
        if (used.Contains(action) || now - lastRequest < 2400) return false;
        if (action is "tool" or "researching" && (used.Contains("tool") || used.Contains("researching"))) return false;
        var delay = (waiting, action) switch { (true, _) => 450, (_, DialogueMode) => 650, _ => 1400 };
        return now - taskChanged >= delay;
    }

    public void Begin(LiveCallViewModel call)
    {
        StopMonitoring();
        monitored = call;
        call.PlaybackQueued += ObservePlayback;
        // No transcript from before the user enabled the companion is eligible.
        firstCaption = call.Captions.Count;
        answering = false;
        observed = null;
        replyAt = null;
        speaking = null;
        clears = call.PlaybackInterrupts;
        started = true;
    }

    private void StopMonitoring()
    {
        if (monitored != null) monitored.PlaybackQueued -= ObservePlayback;
        monitored = null;
        Interlocked.Exchange(ref audibleAt, 0);
    }

    // Live transports can maintain a continuous stream of silence between turns.
    // Match VoicePresence's PCM16 sampling and threshold, without changing playout.
    private void ObservePlayback(string encoded)
    {
        if (encoded.Length == 0) return;
        var buffer = ArrayPool<byte>.Shared.Rent(encoded.Length);
        try
        {
            if (!Convert.TryFromBase64String(encoded, buffer, out var count)) return;
            const double threshold = 4100 * 0.035;
            for (var offset = 0; offset < count; offset += 1920)
            {
                var end = Math.Min(offset + 1920, count);
                long energy = 0;
                for (var i = offset; i + 1 < end; i += 16)
                {
                    var sample = BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(i, 2));
                    energy += sample * sample;
                }

                if (energy <= threshold * threshold * ((end - offset + 15) / 16)) continue;
                Interlocked.Exchange(ref audibleAt, Environment.TickCount64);
                break;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    // Find the caller before limiting context. A single reply can contain
    // several segments before the caller's final revision reaches us.
    private int LastCallerIndex(ObservableCollection<VoiceCaptionViewModel> entries)
    {
        for (var i = entries.Count - 1; i >= firstCaption; i--)
        {
            if (entries[i].Speaker == "user" && !string.IsNullOrWhiteSpace(entries[i].Text)) return i;
        }
        return -1;
    }

    public void Voice(LiveCallViewModel call, CompanionPreferences preferences, long now, bool renderReady)
    {
        if (!started) Begin(call);
        if (clears != call.PlaybackInterrupts) InterruptPlayback(call);

        if (!call.Ready || string.IsNullOrEmpty(call.SessionId))
        {
            Suspend();
            Phase = "idle";
            return;
        }

        var entries = call.Captions;
        var current = ObserveCaption(entries, now);
        var caller = LastCallerIndex(entries);
        var user = caller < 0 ? null : entries[caller];
        if (user != null && user.Id != lastUser) ObserveCaller(user, current, now, renderReady);
        UpdateVoicePhase(call, current, now);

        if (!renderReady)
        {
            // A replacement WebView starts with an empty cue history. Do not replay
            // the previous turn when moving between the page and the pop-out.
            if (Direction != null || pending != null) Stop();
            return;
        }

        if (user != null && user.Id != lastUser)
            RequestReply(call.SessionId, preferences, now, user, entries, caller);
        else if (call.Tasks.LastOrDefault() is { } task)
            RequestActivity(call.SessionId, preferences, now, task);
    }

    private void InterruptPlayback(LiveCallViewModel call)
    {
        Interlocked.Exchange(ref audibleAt, 0);
        clears = call.PlaybackInterrupts;
        Stop();
        Phase = "attend";
        lastSpoken = 0;
        answering = false;
        lastUser = observed ?? lastUser;
    }

    private VoiceCaptionViewModel? ObserveCaption(ObservableCollection<VoiceCaptionViewModel> entries, long now)
    {
        if (entries.Count < firstCaption) firstCaption = entries.Count;
        var current = entries.Count > firstCaption ? entries[^1] : null;
        var revision = current == null ? null : current.Id + "/" + current.Revision;
        if (current != null && revision != speaking)
        {
            speaking = revision;
            lastSpoken = now;
            answering = current.Speaker == AssistantRole;
        }
        return current;
    }

    // Keep the caller turn stable even if the assistant starts before the final revision.
    private void ObserveCaller(VoiceCaptionViewModel user, VoiceCaptionViewModel? current, long now, bool renderReady)
    {
        if (user.Id != observed)
        {
            if (Phase == "speaking" || pending != null || Direction != null) Stop();
            observed = user.Id;
            replyAt = null;
            userRevision = -1;
        }
        if (user.Revision != userRevision)
        {
            userRevision = user.Revision;
            changed = now;
            waitingForScene = !renderReady;
        }
        if (current?.Speaker == AssistantRole) replyAt ??= now;
    }

    private void UpdateVoicePhase(LiveCallViewModel call, VoiceCaptionViewModel? current, long now)
    {
        // Re-entering attend interrupts a sequence. A quiet gap in playout isn't a new turn.
        var lastAudio = Interlocked.Read(ref audibleAt);
        var audible = !call.OutputMuted && lastAudio > 0 && now - lastAudio < 270;
        if (audible) answering = true;
        if (audible || answering && current?.Speaker == AssistantRole && now - lastSpoken < 1250)
            Phase = "speaking";
        else if (answering)
            Phase = "idle";
        else
            Phase = "attend";
    }

    private void RequestReply(string sessionId, CompanionPreferences preferences, long now, VoiceCaptionViewModel user,
        ObservableCollection<VoiceCaptionViewModel> entries, int caller)
    {
        if (waitingForScene && now - changed >= 2400)
        {
            lastUser = user.Id;
            System.Diagnostics.Debug.WriteLine("Companion: expired startup caption");
            return;
        }
        waitingForScene = false;
        if (now - lastRequest < 650) return;
        if (user.Partial ? !replyAt.HasValue || now - replyAt.Value < 250 : replyAt == null && now - changed < 350) return;

        lastUser = user.Id;
        var start = Math.Max(firstCaption, caller - 3);
        var lines = entries.Skip(start).Take(caller - start + 1)
            .Where(item => item.Speaker is "user" or AssistantRole && !string.IsNullOrWhiteSpace(item.Text))
            .Select(item => new CompanionLine(item.Speaker, Clip(item.Text))).ToArray();
        _ = RequestAsync(true, sessionId, new
        {
            style = previous?.Style ?? preferences.StyleName,
            previous,
            recent = recent.ToArray(),
            lines,
            personalize = preferences.Personalize
        }, now);
    }

    private void RequestActivity(string sessionId, CompanionPreferences preferences, long now, VoiceTaskViewModel task)
    {
        var tool = task.Content.LastOrDefault(item => item.IsTool)?.Item;
        string? activity;
        if (task.PendingApproval)
            activity = "approval";
        else if (task.Active)
            activity = ToolActivity(tool?.Status, tool?.FunctionName) ?? "working";
        else if (task.Status is "completed" or "cancelled" or "failed")
            activity = task.Status;
        else
            activity = null;
        if (task.Active && !task.NeedsAttention && Phase != "speaking") Phase = "busy";
        if (activity == null) return;
        var key = task.RunId + "/" + activity;
        if (key != lastActivity)
        {
            lastActivity = key;
            taskChanged = now;
        }
        if (pending != null || now - lastRequest < 2400 || now - taskChanged < 850 || !used.Add(key)) return;

        _ = RequestAsync(true, sessionId, new
        {
            style = previous?.Style ?? preferences.StyleName,
            previous,
            recent = recent.ToArray(),
            activity,
            lines = Array.Empty<CompanionLine>()
        }, now);
    }

    public static string Clip(string text)
    {
        text = text.Trim();
        if (text.Length <= 480) return text;

        return text[(char.IsLowSurrogate(text[^480]) ? ^479 : ^480)..];
    }

    private async Task RequestAsync(bool voice, string id, object payload, long now)
    {
        CancelPending();
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(3.2));
        pending = request;
        lastRequest = now;
        try
        {
            var result = await service.DecideAsync(voice, id, payload, request.Token);
            if (request.IsCancellationRequested || !ReferenceEquals(request, pending) || result is not { Valid: true }) return;

            System.Diagnostics.Debug.WriteLine("Companion: validated direction delivered");
            Direction = result;
            previous = result.Main;
            CueId++;
            if (recent.Count == 4) recent.RemoveAt(0);
            recent.Add(new(result.Gesture, result.Face));
        }
        catch (Exception)
        {
            System.Diagnostics.Debug.WriteLine(request.IsCancellationRequested ? "Companion: request cancelled or expired" : "Companion: request unavailable");
            // Missing endpoint, timeout and failed decisions leave the local activity pose intact.
        }
        finally
        {
            if (ReferenceEquals(request, pending)) pending = null;
        }
    }

    public void Dispose()
    {
        StopMonitoring();
        Stop();
    }
}
