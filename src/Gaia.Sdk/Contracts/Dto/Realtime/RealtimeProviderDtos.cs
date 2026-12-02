using System.Collections.Generic;

namespace Gaia.Sdk.Contracts.Dto.Realtime
{
    public sealed class RealtimeVoiceInfoDto
    {
        public string Id { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public string? Type { get; set; }

        public string? Tone { get; set; }

        public string? Description { get; set; }

        public string DisplayLabel => string.IsNullOrWhiteSpace(Tone) ? (string.IsNullOrWhiteSpace(DisplayName) ? Id : DisplayName) : $"{(string.IsNullOrWhiteSpace(DisplayName) ? Id : DisplayName)} - {Tone}";
    }

    public sealed class RealtimeProviderInfoDto
    {
        public string Name { get; set; } = string.Empty;

        public bool Enabled { get; set; }

        public string DefaultModel { get; set; } = string.Empty;

        public List<RealtimeModelInfoDto> Models { get; set; } = new();

        public string DefaultVoice { get; set; } = string.Empty;

        public List<RealtimeVoiceInfoDto> Voices { get; set; } = new();

        public string DisplayName => Name.ToUpperInvariant();
    }

    public sealed class RealtimeModelInfoDto
    {
        public string Id { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;
    }

    public sealed class RealtimeProvidersResponseDto
    {
        public List<RealtimeProviderInfoDto> Providers { get; set; } = new();
    }
}
