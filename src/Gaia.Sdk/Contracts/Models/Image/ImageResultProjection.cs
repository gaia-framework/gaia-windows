using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;

namespace Gaia.Sdk.Contracts.Models.Image;

/// <summary>Projects only the canonical media tool contracts, never arbitrary URLs in tool text.</summary>
public static class ImageResultProjection
{
    public static IReadOnlyList<MessageContentItem> Read(string? function, string? status, JsonElement? result)
    {
        return ReadMedia(function is "generate_image" or "edit_image" or "layerize_image", "image", status, result,
            preparedLayers: function == "layerize_image");
    }

    public static IReadOnlyList<MessageContentItem> ReadVideos(string? function, string? status, JsonElement? result) =>
        ReadMedia(function == "generate_video", "video", status, result);

    public static IReadOnlyList<MessageContentItem> ReadMusic(string? function, string? status, JsonElement? result) =>
        ReadMedia(function == "generate_music", "audio", status, result);

    private static List<MessageContentItem> ReadMedia(bool supported, string kind, string? status, JsonElement? result,
        bool preparedLayers = false)
    {
        if (!supported || status != "completed" || !result.HasValue)
            return [];

        var value = Unwrap(result.Value);
        var collection = kind == "audio" ? "audio" : kind + "s";
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(collection, out var items)
            || items.ValueKind != JsonValueKind.Array)
            return [];

        var layerDocumentId = preparedLayers ? String(value, "layerDocumentId") : null;
        if (preparedLayers && string.IsNullOrWhiteSpace(layerDocumentId))
            return [];

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var output = new List<MessageContentItem>();
        foreach (var item in items.EnumerateArray())
        {
            var media = ReadItem(item, kind, layerDocumentId, seen);
            if (media == null) continue;

            output.Add(media);
            // Client rendering is bounded even when an older/malformed server exceeds its output limit.
            if (preparedLayers || output.Count == 4) break;
        }

        return output;
    }

    private static JsonElement Unwrap(JsonElement result) =>
        result.ValueKind == JsonValueKind.Object && result.TryGetProperty("value", out var wrapped) ? wrapped : result;

    private static MessageContentItem? ReadItem(JsonElement item, string kind, string? layerDocumentId, HashSet<string> seen)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;

        var id = String(item, "mediaId");
        var type = String(item, "type");
        if (string.IsNullOrWhiteSpace(id) || (type != null && type != kind)) return null;

        var mime = String(item, "mimeType");
        if (mime != null && !mime.StartsWith(kind + "/", StringComparison.OrdinalIgnoreCase)) return null;
        if (!seen.Add(id)) return null;

        return new MessageContentItem
        {
            Type = kind,
            MediaId = id,
            LayerDocumentId = layerDocumentId,
            GenerationModel = String(item, "generationModel"),
            Url = String(item, "url"),
            FileName = String(item, "fileName"),
            MimeType = mime,
            FileSize = item.TryGetProperty("fileSize", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var length) ? length : null,
            UrlExpiresAt = DateTimeOffset.TryParse(String(item, "urlExpiresAt"), System.Globalization.CultureInfo.InvariantCulture, out var expiry) ? expiry : null,
        };
    }

    private static string? String(JsonElement value, string name)
        => value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
