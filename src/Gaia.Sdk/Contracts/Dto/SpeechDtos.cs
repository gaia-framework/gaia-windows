using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Dto
{
    public sealed class SpeechRecognitionResponseDto
    {
        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;
    }

    public sealed class SpeechSynthesisRequestDto
    {
        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;
        [JsonPropertyName("voiceName")]
        public string VoiceName { get; set; } = string.Empty;
        [JsonPropertyName("platform")]
        public string? Platform { get; set; }
        [JsonPropertyName("model")]
        public string? Model { get; set; }
        [JsonPropertyName("instructions")]
        public string? Instructions { get; set; }
    }
}
