using Gaia.Sdk.Contracts.Dto.Realtime;

namespace Gaia.Sdk.Contracts.Dto.Voice;

public sealed class VoiceModelDto
{
    public string Id { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    // Providers can offer the same model name. Keep its qualified ID for the wire.
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayLabel
    {
        get
        {
            var label = string.IsNullOrWhiteSpace(DisplayName) ? ProviderModel : DisplayName;
            return string.IsNullOrWhiteSpace(Provider) || label.Contains(Provider, StringComparison.OrdinalIgnoreCase)
                ? label : $"{label} · {Provider.ToUpperInvariant()}";
        }
    }

    public string Provider { get; set; } = string.Empty;

    public string ProviderModel { get; set; } = string.Empty;

    public string Runtime { get; set; } = "realtime";

    public int ProtocolVersion { get; set; }

    public string WebsocketRoute { get; set; } = "/realtime";

    public List<RealtimeVoiceInfoDto> Voices { get; set; } = new();

    public string DefaultVoice { get; set; } = string.Empty;

    public bool IsDefault { get; set; }

    public string? DefaultDelegationMode { get; set; }

    public VoiceAppTransportsDto? AppTransports { get; set; }

    public VoiceAudioFormatDto Audio { get; set; } = new();

    public VoiceCapabilitiesDto Capabilities { get; set; } = new();

    public VoiceAvailabilityDto Availability { get; set; } = new();

    public bool IsLive => Runtime == "live" && ProtocolVersion == 1 && WebsocketRoute == "/live";

    // An older server can omit the stream rate, but GPT-Live 1.2 still does not accept JPEG frames.
    public static bool RequiresH264(string modelId, int? streamFps) =>
        modelId == "openai:gpt-live-1.2" || streamFps > 0;
}

public sealed class VoiceAudioFormatDto
{
    public string Encoding { get; set; } = "pcm16le";

    public int SampleRate { get; set; } = 24000;

    public int Channels { get; set; } = 1;
}

public sealed class VoiceCapabilitiesDto
{
    public bool ContinuousAudio { get; set; }

    public bool ContinuousVideo { get; set; }

    public int? VideoStreamFps { get; set; }

    public bool DelegatedWork { get; set; }

    public string[]? DelegationModes { get; set; }

    public bool TextContext { get; set; }

    public bool AssistantRecording { get; set; }

    public bool FullCallRecording { get; set; }

    public bool AlignedAssistantRecording { get; set; }
}

public sealed class VoiceAvailabilityDto
{
    public bool Configured { get; set; }

    public string Access { get; set; } = "unverified";
}

public sealed class VoiceCatalogDto
{
    public List<int> ProtocolVersions { get; set; } = new();

    public List<VoiceModelDto> Models { get; set; } = new();
}

public sealed class VoiceRecordingDto
{
    public string Id { get; set; } = string.Empty;

    public string SessionId { get; set; } = string.Empty;

    public int Epoch { get; set; }

    public int Index { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public double StartMs { get; set; }

    public double EndMs { get; set; }

    public string? MediaId { get; set; }

    public VoiceRecordingMediaDto? Media { get; set; }

    public string Timing { get; set; } = string.Empty;

    public string OutputProvenance { get; set; } = string.Empty;

    public string DisplayLabel => $"{(Kind == "assistant" ? "GAIA audio" : "Full call")} · {StartMs / 1000:F0}–{EndMs / 1000:F0} s · {Status}";
}

public sealed class VoiceRecordingMediaDto
{
    public string MediaId { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public DateTimeOffset? UrlExpiresAt { get; set; }
}

public sealed class VoiceRecordingsDto
{
    public string? Status { get; set; }

    public List<VoiceRecordingDto> Recordings { get; set; } = new();
}

public sealed record VoicePlaybackReport(
    long ReceivedSequence,
    long PlayedSamples,
    long QueuedSamples,
    long DiscardedSamples);
