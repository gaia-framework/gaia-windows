using Gaia.Sdk.Contracts.Models.Image;

namespace GaiaDesktop.Shared.Services.Image;

public interface IImageCapabilitiesService
{
    Task<ImageEditingCapabilities?> GetEditingCapabilitiesAsync(CancellationToken cancellationToken = default);
}
