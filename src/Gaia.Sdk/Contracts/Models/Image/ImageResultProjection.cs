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
        var value = result.Value;
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("value", out var wrapped)) value = wrapped;
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(kind == "audio" ? "audio" : kind + "s", out var images)
            || images.ValueKind != JsonValueKind.Array) return [];
        var layerDocumentId = preparedLayers ? String(value, "layerDocumentId") : null;
        if (preparedLayers && string.IsNullOrWhiteSpace(layerDocumentId))
            return [];

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var output = new List<MessageContentItem>();
        foreach (var image in images.EnumerateArray())
        {
            if (image.ValueKind != JsonValueKind.Object) continue;
            var id = String(image, "mediaId");
            var type = String(image, "type");
            if (string.IsNullOrWhiteSpace(id) || (type != null && type != kind)) continue;
            var mime = String(image, "mimeType");
            if (mime != null && !mime.StartsWith(kind + "/", StringComparison.OrdinalIgnoreCase) || !seen.Add(id)) continue;
            output.Add(new MessageContentItem
            {
                Type = kind,
                MediaId = id,
                LayerDocumentId = layerDocumentId,
                GenerationModel = String(image, "generationModel"),
                Url = String(image, "url"),
                FileName = String(image, "fileName"),
                MimeType = mime,
                FileSize = image.TryGetProperty("fileSize", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var length) ? length : null,
                UrlExpiresAt = DateTimeOffset.TryParse(String(image, "urlExpiresAt"), System.Globalization.CultureInfo.InvariantCulture, out var expiry) ? expiry : null,
            });
            // Client rendering is bounded even when an older/malformed server exceeds its output limit.
            if (preparedLayers || output.Count == 4) break;
        }
        return output;
    }

    private static string? String(JsonElement value, string name)
        => value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
