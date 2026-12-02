using Gaia.Sdk.Images;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Models.Image;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Image;

namespace GaiaDesktop.Services.Image
{
    public class GaiaImageService : IImageGenerationService
    {
        private readonly IImagesClient _imagesClient;
        private readonly ILoggerService _loggerService;

        public GaiaImageService(IImagesClient imagesClient, ILoggerService loggerService)
        {
            _imagesClient = imagesClient;
            _loggerService = loggerService;
        }

        public Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest)
            => GenerateImagesAsync(imageRequest, CancellationToken.None);

        public async Task<GenerateImageResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest, CancellationToken cancellationToken)
        {
            try
            {
                var imageResponse = await _imagesClient.GenerateImagesAsync(imageRequest, cancellationToken);
                return imageResponse;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                var status = error is Gaia.Sdk.Core.GaiaApiException apiError ? (int?)apiError.StatusCode : null;
                _loggerService.Error($"Failed to generate images through GAIA API. {ImageFailureDiagnostics.Describe(error, status)}");
                return null;
            }
        }
    }
}
