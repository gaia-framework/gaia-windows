using System.Threading.Tasks;
using GaiaDesktop.Shared.Dto;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Models.Image;
using GaiaDesktop.Shared.Models.Image;
using GaiaDesktop.Shared.Services.Image;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Common;

namespace GaiaDesktop.Services.Image
{
    public class ImageService : IImageService
    {
        private readonly IImageGenerationService _generationService;
        private readonly IUserSettingsService _userSettingsService;

        public ImageService(
            IImageGenerationService generationService,
            IUserSettingsService userSettingsService)
        {
            _generationService = generationService;
            _userSettingsService = userSettingsService;
        }

        public async Task<ImageGenerationResponse?> GenerateImagesAsync(PromptDto imagePrompt, string model)
        {
            var imageRequest = CreateImageRequest(imagePrompt, model);
            return await GenerateImagesAsync(imageRequest, CancellationToken.None);
        }

        public async Task<ImageGenerationResponse?> GenerateImagesAsync(ImageGenerationRequest imageRequest, CancellationToken cancellationToken)
        {
            var generated = await _generationService.GenerateImagesAsync(imageRequest, cancellationToken);
            if (generated == null)
            {
                return null;
            }

            return new ImageGenerationResponse
            {
                ImageUrls = generated.Images,
                Media = generated.Media,
                Settings = new ImageGenerationSettings
                {
                    Model = imageRequest.Model
                }
            };
        }

        private ImageGenerationRequest CreateImageRequest(PromptDto imagePrompt, string model)
        {
            var imageModel = model ?? _userSettingsService.Get<string>(UserSettings.ImageModel) ?? string.Empty;
            return new ImageGenerationRequest
            {
                Model = imageModel,
                Prompt = imagePrompt.Content,
            };
        }
    }
}
