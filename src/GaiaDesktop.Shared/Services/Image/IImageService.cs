using System.Threading.Tasks;
using GaiaDesktop.Shared.Dto;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Models.Image;

namespace GaiaDesktop.Shared.Services.Image
{
    public interface IImageService
    {
        Task<ImageGenerationResponse?> GenerateImagesAsync(PromptDto imagePrompt, string model);
        Task<ImageGenerationResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest, CancellationToken cancellationToken);
    }
}
