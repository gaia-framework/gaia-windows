using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Gaia.Sdk.Contracts.Dto
{
    public class GetVoicesResponseDto
    {
        [JsonPropertyName("platforms")]
        public List<VoicePlatformDto> Platforms { get; set; } = [];
    }

    public class VoicePlatformDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("voices")]
        public List<SpeechVoiceDto> Voices { get; set; } = [];
    }

    public class SpeechVoiceDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("gender")]
        public string Gender { get; set; } = string.Empty;

        [JsonPropertyName("language")]
        public string Language { get; set; } = string.Empty;
    }

    public class CloneVoiceParamsDto
    {
        public required string Name { get; set; }
        public required string Description { get; set; }
        public required string FilePath { get; set; } // Path to the audio file
        public string? Labels { get; set; }
        public string? Provider { get; set; }
    }
}
