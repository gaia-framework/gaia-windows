using Gaia.Sdk.Contracts.Models.Image;

namespace Gaia.Sdk.Images;

public interface IImagesClient
{
    Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest request, CancellationToken cancellationToken = default);
    Task<ImageEditingCapabilities?> GetEditingCapabilitiesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<ImageEditingCapabilities?>(null);
}
