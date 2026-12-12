using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Model;

/// <summary>Optional limits supplied by the expanded chat model catalog.</summary>
public sealed record ModelInputLimits
{
    [JsonPropertyName("maxAttachments")]
    public int? MaxAttachments { get; init; }

    [JsonPropertyName("maxImages")]
    public int? MaxImages { get; init; }

    [JsonPropertyName("maxVideos")]
    public int? MaxVideos { get; init; }

    [JsonPropertyName("maxAudioFiles")]
    public int? MaxAudioFiles { get; init; }

    /// <summary>Combined size of new inline data URLs, including prefixes and base64 encoding.</summary>
    [JsonPropertyName("maxInlineBytes")]
    public long? MaxInlineBytes { get; init; }

    /// <summary>Maximum raw MP4 size per upload. Missing on servers requiring inline video.</summary>
    [JsonPropertyName("maxVideoUploadBytes")]
    public long? MaxVideoUploadBytes { get; init; }

    [JsonPropertyName("maxAudioUploadBytes")]
    public long? MaxAudioUploadBytes { get; init; }

    /// <summary>When present, use the resumable upload protocol for clips with an upload limit.</summary>
    [JsonPropertyName("uploadPartBytes")]
    public int? UploadPartBytes { get; init; }

    [JsonPropertyName("maxAudioRecordingSeconds")]
    public int? MaxAudioRecordingSeconds { get; init; }

    [JsonPropertyName("audioSegmentSeconds")]
    public int? AudioSegmentSeconds { get; init; }

    [JsonPropertyName("maxAudioDurationSeconds")]
    public int? MaxAudioDurationSeconds { get; init; }

    /// <summary>Provider-side budget that can include earlier turns and decoded video soundtracks.</summary>
    [JsonPropertyName("maxDecodedAudioBytes")]
    public long? MaxDecodedAudioBytes { get; init; }
}
