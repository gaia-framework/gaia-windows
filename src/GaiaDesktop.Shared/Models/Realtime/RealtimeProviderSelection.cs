using Gaia.Sdk.Contracts.Dto.Realtime;
using Gaia.Sdk.Contracts.Dto.Voice;

namespace GaiaDesktop.Shared.Models.Realtime
{
    public static class RealtimeProviderSelection
    {
        private const string RealtimeMode = "realtime";

        private static bool IsAvailable(VoiceModelDto model) =>
            model.Availability.Configured && (model.IsLive || model.Runtime == RealtimeMode)
            && !string.IsNullOrWhiteSpace(model.Provider);

        public static List<VoiceModelDto> AvailableModels(VoiceCatalogDto? catalog) =>
            catalog?.Models.Where(IsAvailable).ToList() ?? [];

        private static VoiceModelDto? OpenAiLiveDefault(IEnumerable<VoiceModelDto> available)
        {
            var live = available.Where(model => model.IsLive &&
                string.Equals(model.Provider, "openai", StringComparison.OrdinalIgnoreCase));

            // Earlier catalogs offered 1.2 without marking a default for the Live runtime.
            return live.FirstOrDefault(model => model.IsDefault)
                ?? live.FirstOrDefault(model => model.ProviderModel == "gpt-live-1.2");
        }

        // A configured Live deployment can exist without a legacy Realtime endpoint.
        // Keep the provider order independent of the preferred call model.
        public static IReadOnlyList<RealtimeProviderInfoDto> ForCalls(
            RealtimeProvidersResponseDto? legacy,
            IEnumerable<VoiceModelDto> models)
        {
            var providers = legacy?.Providers.Where(provider => provider.Enabled).ToList() ?? [];
            var configured = models.Where(IsAvailable);

            foreach (var group in configured.GroupBy(model => model.Provider, StringComparer.OrdinalIgnoreCase))
            {
                if (providers.Any(item => string.Equals(item.Name, group.Key, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var primary = OpenAiLiveDefault(group)
                    ?? group.FirstOrDefault(model => model.Runtime == RealtimeMode && model.IsDefault)
                    ?? group.FirstOrDefault(model => model.Runtime == RealtimeMode)
                    ?? group.FirstOrDefault(model => model.IsDefault)
                    ?? group.First();
                providers.Add(new()
                {
                    Name = group.Key,
                    Enabled = true,
                    DefaultModel = primary.ProviderModel,
                    DefaultVoice = primary.DefaultVoice,
                    Voices = primary.Voices
                });
            }

            return providers;
        }

        public static VoiceModelDto? SelectModel(
            IEnumerable<VoiceModelDto> models,
            RealtimeProviderInfoDto? provider,
            string? savedModel = null)
        {
            if (provider == null)
                return null;

            var available = models.Where(model => IsAvailable(model) &&
                string.Equals(model.Provider, provider.Name, StringComparison.OrdinalIgnoreCase)).ToList();

            return available.FirstOrDefault(model => model.Id == savedModel)
                ?? OpenAiLiveDefault(available)
                ?? available.FirstOrDefault(model => model.ProviderModel == provider.DefaultModel)
                ?? available.FirstOrDefault(model => model.Runtime == RealtimeMode)
                ?? available.FirstOrDefault(model => model.IsDefault)
                ?? available.FirstOrDefault();
        }

        public static string? DelegationMode(VoiceModelDto? model)
        {
            if (model?.IsLive != true || !model.Capabilities.DelegatedWork)
                return null;

            var modes = model.Capabilities.DelegationModes;
            var preferred = model.DefaultDelegationMode;

            if (preferred is "client" or "responses" && (modes == null || modes.Contains(preferred)))
                return preferred;

            return modes?.FirstOrDefault(mode => mode is "client" or "responses");
        }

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
