using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using GaiaDesktop.Shared.Services.Voice;

namespace GaiaDesktop.Shared.ViewModels.Voice;

public sealed partial class LiveCallViewModel
{
    private InsightBriefingRequest? pendingBriefing;

    private bool CanHearBriefing => AcceptsText && !outputMuted && !microphoneMuted && !recording && !History && Ready
        && !UsesRtc && conversationId != null && conversationId == insightConversationId;

    public bool HasBriefing => Volatile.Read(ref pendingBriefing) != null && CanHearBriefing;

    public string BriefingLabel => Volatile.Read(ref pendingBriefing)?.Count switch
    {
        null => "",
        1 => "Read one personal update aloud?",
        var count => $"Read {count} personal updates aloud?"
    };

    private void ShowBriefing(InsightBriefingRequest? request)
    {
        if (ReferenceEquals(Interlocked.Exchange(ref pendingBriefing, request), request))
            return;

        _ = dispatcher.RunOnUIThreadAsync(() =>
        {
            OnPropertyChanged(nameof(HasBriefing));
            OnPropertyChanged(nameof(BriefingLabel));
        });
    }

    [RelayCommand]
    private void ReadBriefing()
    {
        if (CanHearBriefing)
            Volatile.Read(ref pendingBriefing)?.Answer(true);
    }

    [RelayCommand]
    private void DismissBriefing() => Volatile.Read(ref pendingBriefing)?.Answer(false);

    private bool ShouldCancelOffer(string? type, JsonElement value, JsonElement payload)
    {
        if (type == "voice.session.ready" && insightOfferAttempted)
            return true;

        if (type is "voice.session.media" or "voice.error" or "voice.session.closed" or "voice.task.result"
            or "voice.request.updated" or "message.persisted" or "voice.recording.updated" or "voice.playback.clear")
            return true;

        if (type is not ("voice.audio.delta" or "conversation.entry.added" or "conversation.entry.updated"))
            return false;

        var pending = Volatile.Read(ref pendingBriefing);
        if (pending == null || !CanHearBriefing || !RequestIdentityMatches(value))
            return true;
        if (type == "voice.audio.delta")
            return !pending.AssistantAudio();

        // Recovery snapshots and typed messages never enter this path.
        if (!payload.TryGetProperty("entry", out var entry) || entry.ValueKind != JsonValueKind.Object ||
            RequestText(entry, "sessionId") is { } entrySession && entrySession != SessionId)
            return true;

        return !pending.Observe(RequestText(entry, "speaker") ?? "", RequestText(entry, "id") ?? "",
            Dimension(entry, "revision"), RequestText(entry, "text") ?? "", type == "conversation.entry.added");
    }
}
