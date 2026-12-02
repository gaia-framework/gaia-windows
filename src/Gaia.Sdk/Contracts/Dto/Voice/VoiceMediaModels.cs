namespace Gaia.Sdk.Contracts.Dto.Voice;

public sealed class VoiceAppTransportsDto
{
    public string[] Supported { get; set; } = ["websocket"];

    public string Preferred { get; set; } = "websocket";

    public bool WebsocketFallbackEnabled { get; set; }
}

public sealed class VoiceMediaGrantDto
{
    public string Transport { get; set; } = "";

    public int MediaGeneration { get; set; }

    public string Url { get; set; } = "";

    public string Token { get; set; } = "";

    public string Room { get; set; } = "";

    public string Identity { get; set; } = "";

    public string AssistantIdentity { get; set; } = "";

    public string AssistantTrack { get; set; } = "";

    public string MicrophoneTrack { get; set; } = "";
}

public sealed record VoiceRtcPlaybackReport(
    int MediaGeneration,
    double PlaybackSeconds,
    bool Playing,
    string Room,
    string AssistantTrackId,
    string MicrophoneTrackId,
    string Provenance = "rtc_track_statistics",
    long? ReceivedBytes = null,
    long? SentBytes = null,
    double? AudioEnergy = null,
    long? PacketsReceived = null,
    long? ConcealedSamples = null,
    double? Jitter = null);
