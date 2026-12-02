using System.Text.Json.Serialization;

namespace Gaia.Sdk.Contracts.Models.Image
{
    public class GenerateImageResponse
    {
        [JsonPropertyName("images")]
        public List<string> Images { get; set; } = new();

        [JsonPropertyName("media")]
        public List<Gaia.Sdk.Contracts.Dto.Media.MediaDto> Media { get; set; } = new();
    }
}
