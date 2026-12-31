using System.Text.Json;

namespace GaiaDesktop.Shared.ViewModels.Voice;

/// <summary>Reconciles provider audio previews with GAIA's ordered Realtime entries for one call.</summary>
internal sealed class RealtimeTranscript
{
    private readonly Dictionary<string, Dictionary<string, string>> entries = [];
    private string preview = string.Empty;
    private bool canonicalAssistant;

    public string Text => string.Join(Environment.NewLine, entries.Values
        .Select(parts => string.Join(Environment.NewLine, parts.Values))
        .Append(preview)
        .Where(line => !string.IsNullOrWhiteSpace(line)));

    public void Clear()
    {
        entries.Clear();
        preview = string.Empty;
        canonicalAssistant = false;
    }

    // A raw audio delta may precede the matching canonical text by one event.
    // Only the canonical assistant text supersedes this preview, never the user's transcript or a tool.
    public bool AppendPreview(string delta)
    {
        if (canonicalAssistant) return false;

        preview += delta;
        return true;
    }

    public void FinishPreview()
    {
        if (string.IsNullOrEmpty(preview)) return;

        entries.Add(Guid.NewGuid().ToString(), new() { ["text"] = preview });
        preview = string.Empty;
    }

    private static string? Read(JsonElement source, string key) =>
        source.ValueKind == JsonValueKind.Object && source.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public bool Apply(JsonElement data)
    {
        data.TryGetProperty("message", out var message);
        data.TryGetProperty("contentItem", out var item);
        var role = Read(data, "entryRole") ?? Read(data, "role") ?? Read(message, "role");
        var part = Read(data, "contentItemId") ?? Read(item, "contentItemId");
        var id = Read(data, "entryId") ?? part ?? Read(data, "messageId") ?? Read(message, "id");
        if (string.IsNullOrWhiteSpace(id)) return false;

        var parts = GetParts(id, role);
        if (parts == null)
            return false;

        switch (Read(data, "type"))
        {
            case "conversation.entry.delta":
                if (Read(data, "contentType") is not (null or "text") || Read(data, "delta") is not { } delta)
                    return false;

                parts[part ?? id] = parts.GetValueOrDefault(part ?? id) + delta;
                break;

            case "conversation.entry.content_item.updated":
                if (Read(item, "type") is not (null or "text") || (Read(item, "text") ?? Read(data, "text")) is not { } text)
                    return false;

                parts[part ?? id] = text;
                break;

            case "conversation.entry.completed":
            case "conversation.message.persisted":
                var complete = CompletedParts(data, message, id);
                if (complete == null)
                    return false;
                parts = complete;
                break;

            default:
                return false;
        }

        if (role == "assistant")
        {
            preview = string.Empty;
            canonicalAssistant = true;
        }

        entries[id] = parts;
        return true;
    }

    private Dictionary<string, string>? GetParts(string id, string? role)
    {
        if (entries.TryGetValue(id, out var parts))
            return parts;

        return role is "assistant" or "user" ? [] : null;
    }

    private static Dictionary<string, string>? CompletedParts(JsonElement data, JsonElement message, string id)
    {
        if (!data.TryGetProperty("content", out var content)
            && (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out content)))
            return null;

        if (content.ValueKind != JsonValueKind.Array) return null;

        var complete = new Dictionary<string, string>();
        foreach (var value in content.EnumerateArray())
        {
            if (Read(value, "type") == "text" && Read(value, "text") is { } finalText)
                complete[Read(value, "contentItemId") ?? $"{id}/{complete.Count}"] = finalText;
        }

        return complete.Count == 0 ? null : complete;
    }
}
