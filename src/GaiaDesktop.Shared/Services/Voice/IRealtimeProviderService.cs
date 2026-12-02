using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Dto.Voice;
using System.Threading.Tasks;

namespace GaiaDesktop.Shared.Services.Voice
{
    public interface IRealtimeProviderService
    {
        Task<RealtimeProvidersResponseDto?> GetProvidersAsync();

        async Task<VoiceCatalogDto> GetVoiceModelsAsync()
        {
            var providers = await GetProvidersAsync();

            return new VoiceCatalogDto
            {
                Models = providers?.Providers.SelectMany(provider => provider.Models.Select(model => new VoiceModelDto { Id = $"{provider.Name}:{model.Id}", DisplayName = model.DisplayName, Provider = provider.Name, ProviderModel = model.Id, Voices = provider.Voices.ToList(), DefaultVoice = provider.DefaultVoice, Availability = new() { Configured = provider.Enabled }, })).ToList() ?? new()
            };
        }
    }
}
