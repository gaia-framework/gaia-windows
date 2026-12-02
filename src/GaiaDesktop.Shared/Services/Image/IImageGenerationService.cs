using System.Threading.Tasks;
using System.Collections.Generic;
using Gaia.Sdk.Contracts.Models.Image;

namespace GaiaDesktop.Shared.Services.Image
{
    public interface IImageGenerationService
    {
        Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest);
        Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest, CancellationToken cancellationToken);
    }
}
