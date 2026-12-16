using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Dto.Media;

public sealed class MediaDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("mimeType")]
    public string MimeType { get; set; } = string.Empty;

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("signedUrl")]
    public string SignedUrl { get; set; } = string.Empty;

    [JsonPropertyName("signedUrlExpiresAt")]
    public DateTimeOffset SignedUrlExpiresAt { get; set; }

    [JsonPropertyName("fileSize")]
    public long FileSize { get; set; }

    [JsonPropertyName("origin")]
    public string Origin { get; set; } = string.Empty;

    [JsonPropertyName("metadata")]
    public Dictionary<string, object?>? Metadata { get; set; }

    [JsonPropertyName("duration")]
    public double? Duration { get; set; }

    [JsonPropertyName("resolution")]
    public MediaResolutionDto? Resolution { get; set; }

    [JsonPropertyName("prompt")]
    public string? Prompt { get; set; }

    [JsonPropertyName("generationModel")]
    public string? GenerationModel { get; set; }

    [JsonPropertyName("listedAt")]
    public DateTimeOffset? ListedAt { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("createdAt")]
    public DateTimeOffset CreatedAt { get; set; }

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset UpdatedAt { get; set; }

    [JsonIgnore]
    public bool IsImage => Type == "image";

    [JsonIgnore]
    public bool IsAudio => Type == "audio";

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public bool IsMusic => IsAudio && HasFlag("music");

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public bool IsEditableMusic => IsMusic && HasFlag("editable");

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public string? SongText => IsMusic ? ReadText("songText") : null;

    [JsonIgnore, Newtonsoft.Json.JsonIgnore]
    public string? SongTitle => IsMusic ? ReadText("songTitle")?.Trim() : null;

    private string? ReadText(string name) => Metadata?.GetValueOrDefault(name) switch
    {
        string value => value,
        JsonElement { ValueKind: JsonValueKind.String } value => value.GetString(),
        _ => null,
    };

    private bool HasFlag(string name) => Metadata?.GetValueOrDefault(name) is
        true or JsonElement { ValueKind: JsonValueKind.True };

    [JsonIgnore]
    public bool IsVideo => Type == "video";

    [JsonIgnore]
    public bool IsDocument => Type == "document";

    [JsonIgnore]
    public bool IsFile => Type == "file";

    [JsonIgnore]
    public bool IsDownloadableFile => IsDocument || IsFile;

    [JsonIgnore]
    public string? ImageSignedUrl => IsImage ? SignedUrl : null;

    [JsonIgnore]
    public string? AudioSignedUrl => IsAudio ? SignedUrl : null;

    [JsonIgnore]
    public string? VideoSignedUrl => IsVideo ? SignedUrl : null;

    [JsonIgnore]
    public string FileSizeLabel => FileSize switch
    {
        < 1024 => $"{FileSize} B",
        < 1024 * 1024 => $"{FileSize / 1024d:0.#} KB",
        < 1024L * 1024L * 1024L => $"{FileSize / (1024d * 1024d):0.#} MB",
        _ => $"{FileSize / (1024d * 1024d * 1024d):0.#} GB",
    };
}

public sealed class MediaResolutionDto
{
    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }
}

public sealed class MediaListResponseDto
{
    [JsonPropertyName("items")]
    public List<MediaDto> Items { get; set; } = new();

    [JsonPropertyName("nextCursor")]
    public string? NextCursor { get; set; }
}

public sealed class MediaListQuery
{
    public string? Cursor { get; set; }
    public int Limit { get; set; } = 48;
    public string? Type { get; set; }
    public string? Origin { get; set; }
    public string? Query { get; set; }
    public string Sort { get; set; } = "newest";
}
