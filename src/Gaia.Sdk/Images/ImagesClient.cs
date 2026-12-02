using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Image;

namespace Gaia.Sdk.Images;

public sealed class ImagesClient : GaiaApiClient, IImagesClient
{
    public Task<ImageEditingCapabilities?> GetEditingCapabilitiesAsync(CancellationToken cancellationToken = default)
        => SendJsonOrDefaultAsync<ImageEditingCapabilities>(HttpMethod.Get, "/images/edits/capabilities", null, cancellationToken);
    public ImagesClient(
        HttpClient httpClient,
        IGaiaEndpointProvider endpointProvider,
        IGaiaTokenProvider tokenProvider,
        IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler)
    {
    }

    public Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest request, CancellationToken cancellationToken = default)
    {
        return SendJsonOrDefaultAsync<GenerateImageResponse>(HttpMethod.Post, "/images", request.ToWireBody(), cancellationToken);
    }
}
