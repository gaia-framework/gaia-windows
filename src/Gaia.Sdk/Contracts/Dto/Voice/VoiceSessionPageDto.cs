namespace Gaia.Sdk.Contracts.Dto.Voice;

public sealed class VoiceSessionSummaryDto
{
    public string SessionId { get; set; } = "";

    public string ConversationId { get; set; } = "";

    public string ModelId { get; set; } = "";

    public string Voice { get; set; } = "";

    public string Status { get; set; } = "";

    public long StartedAt { get; set; }

    public long UpdatedAt { get; set; }

    public string RecordingStatus { get; set; } = "";

    public string DisplayLabel => $"{DateTimeOffset.FromUnixTimeMilliseconds(StartedAt).ToLocalTime():g} · {Status}";
}

public sealed class VoiceSessionPageDto
{
    public List<VoiceSessionSummaryDto> Sessions { get; set; } = [];

    public string? NextCursor { get; set; }
}
