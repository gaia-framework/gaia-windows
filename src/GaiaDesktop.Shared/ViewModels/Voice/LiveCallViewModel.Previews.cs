using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.Voice;

public sealed partial class LiveCallViewModel
{
    // Previews may be revised or interrupted. Only conversation entries feed the
    // transcript, chat timeline, approval flow, and saved recording links.
    private readonly Lock previewGate = new();
    private readonly Dictionary<string, (string Id, string Text)> previews = new();
    private bool previewQueued;
    private string captionPreview = "";

    public string CaptionPreview
    {
        get => captionPreview;
        private set => SetProperty(ref captionPreview, value);
    }

    private void PreviewCaption(JsonElement envelope, JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
            return;

        var speaker = RequestText(payload, "speaker");
        var id = RequestText(payload, "id");
        var text = RequestText(payload, "text");

        if (speaker is not ("user" or "assistant") || string.IsNullOrWhiteSpace(id) || text == null)
            return;

        UpdateCaptionPreview(envelope, speaker, id, text);
    }

    private void UpdateCaptionPreview(JsonElement envelope, string speaker, string? id, string text)
    {
        var current = session;
        var token = lifetime?.Token ?? CancellationToken.None;

        lock (previewGate)
        {
            if (!Ready || !ReferenceEquals(current, session) || !RequestIdentityMatches(envelope))
                return;

            if (text.Length == 0)
            {
                // A late clear for an earlier turn must not erase the new one.
                if (!previews.TryGetValue(speaker, out var previous) || (id != null && id != previous.Id))
                    return;

                previews.Remove(speaker);
            }
            else if (id != null)
                previews[speaker] = (id, text);

            // Each update is a snapshot. Keep only the newest per speaker when
            // rendering falls behind, without delaying incoming audio.
            if (previewQueued)
                return;

            previewQueued = true;
        }

        presentation.Post(ShowCaptionPreview, OnAudioFailed, token);
    }

    private void ShowCaptionPreview()
    {
        string text;

        lock (previewGate)
        {
            previewQueued = false;
            text = string.Join('\n', previews.Select(pair =>
                $"{(pair.Key == "user" ? "You" : "Assistant")}: {pair.Value.Text}"));
        }

        CaptionPreview = text;
    }

    private void ResetCaptionPreview()
    {
        lock (previewGate)
        {
            previewQueued = false;
            previews.Clear();
        }

        CaptionPreview = "";
    }
}
