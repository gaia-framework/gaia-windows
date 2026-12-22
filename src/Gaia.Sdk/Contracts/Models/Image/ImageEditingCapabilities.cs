using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Image;

public sealed class ImageEditingCapabilities
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("defaultModel")] public string? DefaultModel { get; set; }
    [JsonPropertyName("models")] public List<ImageEditingModel> Models { get; set; } = [];
    [JsonPropertyName("limits")] public ImageEditingLimits? Limits { get; set; }
}

public sealed class ImageEditingLimits
{
    [JsonPropertyName("maxInputImages")] public int MaxInputImages { get; set; } = 4;
    [JsonPropertyName("maxInputPixels")] public long MaxInputPixels { get; set; }
}

public sealed class ImageEditingModel
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("displayName")] public string? DisplayName { get; set; }
    [JsonPropertyName("provider")] public string? Provider { get; set; }
    [JsonPropertyName("supportsMask")] public bool SupportsMask { get; set; }
    [JsonPropertyName("maxInputImages")] public int MaxInputImages { get; set; }
    [JsonPropertyName("sizes")] public List<string> Sizes { get; set; } = [];
    [JsonPropertyName("capabilities")] public ImageModelCapabilities? Capabilities { get; set; }
}

public sealed class ImageModelCapabilities
{
    [JsonPropertyName("sizes")] public List<string> Sizes { get; set; } = [];
    [JsonPropertyName("maxOutputImages")] public int? MaxOutputImages { get; set; }
    [JsonPropertyName("supportsLayerEditor")] public bool SupportsLayerEditor { get; set; }
    [JsonPropertyName("layerization")] public string? Layerization { get; set; }
    [JsonPropertyName("sourceOperations")] public List<string> SourceOperations { get; set; } = [];
    [JsonPropertyName("upscaleSizes")] public List<string> UpscaleSizes { get; set; } = [];
    [JsonPropertyName("qualities")] public List<string> Qualities { get; set; } = [];
    [JsonPropertyName("backgrounds")] public List<string> Backgrounds { get; set; } = [];
    [JsonPropertyName("outputFormats")] public List<string> OutputFormats { get; set; } = [];
    [JsonPropertyName("outputCompression")] public bool OutputCompression { get; set; }
    [JsonPropertyName("customSize")] public ImageCustomSize? CustomSize { get; set; }
}

public sealed class ImageCustomSize
{
    [JsonPropertyName("multiple")] public int Multiple { get; set; }
    [JsonPropertyName("maxEdge")] public int MaxEdge { get; set; }
    [JsonPropertyName("minPixels")] public long MinPixels { get; set; }
    [JsonPropertyName("maxPixels")] public long MaxPixels { get; set; }
    [JsonPropertyName("maxAspectRatio")] public double MaxAspectRatio { get; set; }
}
