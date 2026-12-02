using System.Collections.Generic;

namespace GaiaDesktop.Shared.Models.Image
{
    public class ImageGenerationResponse
    {
        public IEnumerable<string> ImageUrls { get; set; } = new List<string>();
        public IReadOnlyList<Gaia.Sdk.Contracts.Dto.Media.MediaDto> Media { get; set; } = new List<Gaia.Sdk.Contracts.Dto.Media.MediaDto>();
        public ImageGenerationSettings Settings { get; set; } = new();
    }
}
