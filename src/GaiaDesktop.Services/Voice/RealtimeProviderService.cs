using Gaia.Sdk.Realtime;
using Gaia.Sdk.Voice;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Voice;

namespace GaiaDesktop.Services.Voice
{
    public sealed class RealtimeProviderService : IRealtimeProviderService
    {
        private readonly IRealtimeClient _realtimeClient;
        private readonly ILoggerService _loggerService;
        private readonly IVoiceClient? _voiceClient;

        public RealtimeProviderService(IRealtimeClient realtimeClient, ILoggerService loggerService, IVoiceClient? voiceClient = null)
        {
            _realtimeClient = realtimeClient;
            _loggerService = loggerService;
            _voiceClient = voiceClient;
        }

        public async Task<VoiceCatalogDto> GetVoiceModelsAsync()
        {
            if (_voiceClient == null)
                return new VoiceCatalogDto();

            return await _voiceClient.GetModelsAsync();
        }

        public async Task<RealtimeProvidersResponseDto?> GetProvidersAsync()
        {
            try
            {
                return await _realtimeClient.GetProvidersAsync();
            }
            catch (Exception ex)
            {
                _loggerService.Error(ex, "Failed to get realtime providers from GAIA API.");

                return null;
            }
        }
    }
}
