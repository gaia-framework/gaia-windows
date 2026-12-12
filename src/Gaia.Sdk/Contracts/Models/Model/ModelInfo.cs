using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Models.Model
{
    public class ModelInfo
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("displayName")]
        public string DisplayName { get; set; } = string.Empty;

        [JsonPropertyName("provider")]
        public string Provider { get; set; } = string.Empty;

        [JsonPropertyName("providerModel")]
        public string ProviderModel { get; set; } = string.Empty;

        [JsonPropertyName("supportsInstructions")]
        public bool? SupportsInstructions { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("inputModalities")]
        public List<string> InputModalities { get; set; } = new();

        [JsonPropertyName("inputLimits")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ModelInputLimits? InputLimits { get; set; }

        [JsonPropertyName("videoUnderstanding")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public VideoUnderstandingCapabilities? VideoUnderstanding { get; set; }

        [JsonPropertyName("supportsFastMode")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public bool? SupportsFastMode { get; set; }

        [JsonPropertyName("outputModalities")]
        public List<string> OutputModalities { get; set; } = new();

        [JsonPropertyName("supportsTools")]
        public bool? SupportsTools { get; set; }

        [JsonPropertyName("supportsConversationalImageEditing")]
        public bool? SupportsConversationalImageEditing { get; set; }

        [JsonPropertyName("capabilities")]
        public Image.ImageModelCapabilities? Capabilities { get; set; }
    }

    public class ModelApiResponse
    {
        [JsonPropertyName("models")]
        public List<ModelInfo> Models { get; set; } = [];

        [JsonPropertyName("defaultModel")]
        public string DefaultModel { get; set; } = string.Empty;
    }
}
