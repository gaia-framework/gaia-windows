using System.Text.Json.Serialization;

namespace Gaia.Sdk.Code;

/// <summary>Metadata for a Code turn attachment. Its contents are fetched using the session that owns it.</summary>
public sealed record CodeAttachment(Guid Id, string Name, string MimeType, int Size)
{
    public const int CountLimit = 20;
    public const int TotalByteLimit = 128 * 1024 * 1024;

    [JsonIgnore]
    public string? Kind => MimeType switch
    {
        "image/jpeg" or "image/png" or "image/webp" => "image",
        "audio/mpeg" or "audio/wav" or "audio/mp4" or "audio/ogg" or "audio/webm" => "audio",
        "video/mp4" => "video",
        _ => null
    };

    [JsonIgnore]
    public int ByteLimit => Kind switch
    {
        "image" => 20 * 1024 * 1024,
        "audio" => 32 * 1024 * 1024,
        "video" => TotalByteLimit,
        _ => 0
    };

    [JsonIgnore]
    public bool Valid => ValidId(Id) && Size > 0 && Size <= ByteLimit && !string.IsNullOrWhiteSpace(Name)
        && Name.Length <= 180 && Name == Name.Trim() && Name is not ("." or "..")
        && !Name.Any(char.IsControl) && Name.IndexOfAny(['/', '\\']) < 0;

    internal static bool ValidId(Guid id) => id.Version == 4 && (id.Variant & 12) == 8;
}
