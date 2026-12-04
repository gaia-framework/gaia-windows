using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.Image;

namespace Gaia.Sdk.Images;

public sealed class ImagesClient : GaiaApiClient, IImagesClient
{
    public async Task<string> UploadEditMaskAsync(string sourceMediaId, ReadOnlyMemory<byte> png, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceMediaId);
        if (png.IsEmpty) throw new ArgumentException("The mask must contain a PNG.", nameof(png));
        var result = await SendJsonAsync<UploadedMask>(HttpMethod.Post, "/images/edits/masks", new
        {
            maskSourceMediaId = sourceMediaId,
            dataUrl = "data:image/png;base64," + Convert.ToBase64String(png.Span)
        }, cancellationToken);
        if (string.IsNullOrWhiteSpace(result.MediaId)) throw new InvalidDataException("The server did not return a mask ID.");
        return result.MediaId;
    }

    private sealed record UploadedMask(string MediaId);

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
