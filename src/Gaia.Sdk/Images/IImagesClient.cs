using Gaia.Sdk.Contracts.Models.Image;

namespace Gaia.Sdk.Images;

public interface IImagesClient
{
    Task<string> UploadEditMaskAsync(string sourceMediaId, ReadOnlyMemory<byte> png, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("This image client does not support painted selections.");

    Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest request, CancellationToken cancellationToken = default);
    Task<ImageEditingCapabilities?> GetEditingCapabilitiesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<ImageEditingCapabilities?>(null);
}
