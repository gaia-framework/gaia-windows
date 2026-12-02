namespace Gaia.Sdk.Contracts.Models.RealtimeMedia;

public sealed class RealtimeMediaProfile
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Width is > 0 && Height is > 0 ? $"{Width}x{Height} - {FramesPerSecond} FPS ({Id})" : Id;
    public string Id { get; set; } = string.Empty;
    public string Kind { get; set; } = "video";
    public string Codec { get; set; } = "h264";
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int? FramesPerSecond { get; set; }
    public int? BitrateBps { get; set; }
    public int? SampleRate { get; set; }
    public int? Channels { get; set; }
}

public sealed class RealtimeMediaSourceDescriptor
{
    public string SourceId { get; set; } = string.Empty;
    public string? Label { get; set; }
    public List<string> Kinds { get; set; } = new();
    public List<RealtimeMediaProfile> Profiles { get; set; } = new();
    public List<string> PublisherModes { get; set; } = new();
    public bool? Interactive { get; set; }
}

public sealed class RealtimeMediaSession
{
    public string Id { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string Transport { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public int Revision { get; set; }
    public DateTimeOffset LeaseExpiresAt { get; set; }
    public DateTimeOffset MaximumEndsAt { get; set; }
    public string? FailureCode { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Provider { get; set; } = "livekit";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class RealtimeMediaRecording
{
    public string Id { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string? MediaId { get; set; }
    public bool Interrupted { get; set; }
    public int Revision { get; set; }
    public string UserId { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public string? FailureCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class RealtimeMediaAnalysis
{
    public string Id { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Prompt { get; set; } = string.Empty;
    public int FrameCount { get; set; }
    public bool RetainEvidence { get; set; }
    public string? ConversationId { get; set; }
    public string? RunId { get; set; }
    public string? FailureCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class RealtimeMediaCapabilities
{
    public bool Enabled { get; set; }
    public bool Ready { get; set; }
    public bool VisionEnabled { get; set; }
    public string Provider { get; set; } = "livekit";
    public string? Reason { get; set; }
}

public sealed record StartRealtimeMediaRecordingRequest(int? DurationSeconds = null);
public sealed record AnalyzeRealtimeMediaRequest(string Prompt, int FrameCount = 3, bool RetainEvidence = false);

public sealed class RealtimeMediaViewerGrant
{
    public string WebsocketUrl { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class RealtimeMediaSnapshot
{
    public string MediaId { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

public sealed record CreateRealtimeMediaSessionRequest(
    string DeviceId,
    string SourceId,
    string ProfileId,
    string IdempotencyKey,
    int? MaximumSeconds = null);
