using Gaia.Sdk.Speech;
using Gaia.Sdk.Contracts.Dto;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Speech;

namespace GaiaDesktop.Services.Speech
{
    public class VoiceService : IVoiceService
    {
        private readonly ISpeechClient _speechClient;
        private readonly ILoggerService _loggerService;

        public VoiceService(ISpeechClient speechClient, ILoggerService loggerService)
        {
            _speechClient = speechClient;
            _loggerService = loggerService;
        }

        /// <summary>
        /// Fetches the list of available voices.
        /// </summary>
        public async Task<GetVoicesResponseDto?> GetVoicesAsync()
        {
            try
            {
                return await _speechClient.GetVoicesAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get voices from GAIA API.");
                return null;
            }
        }

        /// <summary>
        /// Clones a voice by uploading an audio file.
        /// </summary>
        public async Task<bool> CloneVoiceAsync(CloneVoiceParamsDto parameters)
        {
            try
            {
                return await _speechClient.CloneVoiceAsync(parameters);
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to clone voice through GAIA API.");
                return false;
            }
        }
    }
}
