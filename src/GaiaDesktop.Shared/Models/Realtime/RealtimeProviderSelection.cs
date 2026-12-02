using Gaia.Sdk.Contracts.Dto.Realtime;

namespace GaiaDesktop.Shared.Models.Realtime
{
    public static class RealtimeProviderSelection
    {
        public static RealtimeProviderInfoDto? SelectProvider(
            IEnumerable<RealtimeProviderInfoDto> providers,
            string? savedProvider)
        {
            ArgumentNullException.ThrowIfNull(providers);

            var enabledProviders = providers.Where(provider => provider.Enabled).ToList();
            return enabledProviders.FirstOrDefault(provider =>
                       string.Equals(provider.Name, savedProvider, StringComparison.OrdinalIgnoreCase))
                   ?? enabledProviders.FirstOrDefault();
        }

        public static RealtimeVoiceInfoDto? SelectVoice(
            RealtimeProviderInfoDto provider,
            string? savedVoice)
        {
            ArgumentNullException.ThrowIfNull(provider);

            return provider.Voices.FirstOrDefault(voice =>
                       string.Equals(voice.Id, savedVoice, StringComparison.OrdinalIgnoreCase))
                   ?? provider.Voices.FirstOrDefault(voice =>
                       string.Equals(voice.Id, provider.DefaultVoice, StringComparison.OrdinalIgnoreCase))
                   ?? provider.Voices.FirstOrDefault();
        }
    }
}
