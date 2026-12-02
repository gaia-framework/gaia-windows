using GaiaDesktop.Shared.Dto;
using Gaia.Sdk.Contracts.Dto;
using GaiaDesktop.Shared.Models.Image;

namespace GaiaDesktop.Shared.Events
{
    public class ImageGeneratedEvent
    {
        public PromptDto PromptDto { get; set; } = new();
        public ImageGenerationResponse ImageGenerationResponse { get; set; } = new();
    }
}
