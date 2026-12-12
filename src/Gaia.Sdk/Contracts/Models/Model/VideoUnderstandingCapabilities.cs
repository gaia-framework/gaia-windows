using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Model;

/// <summary>Processing choices for the selected chat model. Unknown modes can be ignored by older apps.</summary>
public sealed record VideoUnderstandingCapabilities
{
    [JsonPropertyName("allowedExecutionModes")]
    public string[] AllowedExecutionModes { get; init; } = [];

    [JsonPropertyName("defaultExecutionMode")]
    public string DefaultExecutionMode { get; init; } = "";

    [JsonPropertyName("reviewModes")]
    public string[] ReviewModes { get; init; } = [];

    [JsonPropertyName("hostedFileExpirySeconds")]
    public int? HostedFileExpirySeconds { get; init; }

    [JsonPropertyName("maxHostedVideoBytes")]
    public long? MaxHostedVideoBytes { get; init; }
}
