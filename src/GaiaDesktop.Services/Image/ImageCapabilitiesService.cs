using Gaia.Sdk.Images;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Services.Image;

namespace GaiaDesktop.Services.Image;

public sealed class ImageCapabilitiesService(IImagesClient images) : IImageCapabilitiesService
{
    public Task<ImageEditingCapabilities?> GetEditingCapabilitiesAsync(CancellationToken cancellationToken = default)
        => images.GetEditingCapabilitiesAsync(cancellationToken);
}
