using System.Text.Json;
using Gaia.Sdk.Speech;

namespace GaiaDesktop.Shared.ViewModels;

public sealed class SpeechTranscript
{
    public sealed class Segment(string id)
    {
        public string Id { get; } = id;
        public string? Speaker { get; internal set; }
        public double? StartSeconds { get; internal set; }
        public double? EndSeconds { get; internal set; }
        public string Text { get; internal set; } = "";
        public string? Previous { get; internal set; }
        public bool Final { get; internal set; }
    }

    private readonly Dictionary<string, Segment> _items = [];

    public string Apply(JsonElement update)
    {
        if (!update.TryGetProperty("itemId", out var item) || item.GetString() is not { Length: > 0 } id)
            return Render();
        if (!_items.TryGetValue(id, out var segment))
            _items[id] = segment = new Segment(id);
        if (update.TryGetProperty("previousItemId", out var previous))
            segment.Previous = previous.GetString();
        var type = update.GetProperty("type").GetString();
        if ((!segment.Final || type == "transcription.final") && update.TryGetProperty("text", out var text))
            segment.Text = text.GetString() ?? "";
        if (type == "transcription.final")
            ApplyFinalMetadata(segment, update);

        segment.Final |= type == "transcription.final";
        return Render();
    }

    private static void ApplyFinalMetadata(Segment segment, JsonElement update)
    {
        if (update.TryGetProperty("speaker", out var speaker)) segment.Speaker = speaker.GetString();
        if (update.TryGetProperty("startSeconds", out var start) && start.ValueKind == JsonValueKind.Number) segment.StartSeconds = start.GetDouble();
        if (update.TryGetProperty("endSeconds", out var end) && end.ValueKind == JsonValueKind.Number) segment.EndSeconds = end.GetDouble();
    }

    private string Render() => string.Join(Environment.NewLine, OrderedItems().Where(s => s.Text.Length > 0).Select(s => s.Text));

    public static string FormatSegment(string text, string? speaker, double? start, double? end)
    {
        var timing = start.HasValue
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[{start:F2}–{end?.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) ?? "…"}s] ")
            : "";
        return timing + (string.IsNullOrEmpty(speaker) ? "" : $"Speaker {speaker}: ") + text;
    }

    public sealed record TimedWord(string Text, string Range);

    public static TimedWord[] WordTimings(Transcript? result) => result?.Words?
        .Where(word => word.StartSeconds.HasValue || word.EndSeconds.HasValue)
        .Select(word => new TimedWord(word.Text, (word.StartSeconds, word.EndSeconds) switch
        {
            (double start, double end) => $"{start:F2}–{end:F2} s",
            (double start, _) => $"From {start:F2} s",
            _ => $"Until {word.EndSeconds:F2} s"
        })).ToArray() ?? [];

    public static string FormatFile(Transcript result) => result.Segments is { Length: > 0 } segments
        ? string.Join(Environment.NewLine, segments.Where(s => s.Text.Length > 0).Select(s => FormatSegment(s.Text, s.Speaker, s.StartSeconds, s.EndSeconds)))
        : result.Text;

    public IEnumerable<Segment> OrderedItems()
    {
        var remaining = _items.Keys.ToList();
        var emitted = new HashSet<string>();
        while (remaining.Count > 0)
        {
            var index = remaining.FindIndex(id => _items[id].Previous is not { } previous ||
                !_items.ContainsKey(previous) || emitted.Contains(previous));
            if (index < 0) index = 0;
            var id = remaining[index];
            remaining.RemoveAt(index);
            emitted.Add(id);
            yield return _items[id];
        }
    }
}
