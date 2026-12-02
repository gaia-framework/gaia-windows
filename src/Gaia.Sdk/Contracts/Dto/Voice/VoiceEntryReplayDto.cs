namespace Gaia.Sdk.Contracts.Dto.Voice;

public sealed class VoiceEntryReplayDto
{
    public string SessionId { get; set; } = "";

    public string EntryId { get; set; } = "";

    public string Scope { get; set; } = "";

    public int Revision { get; set; } = -1;

    public string Status { get; set; } = "";

    public string? Reason { get; set; }

    public string? MediaId { get; set; }

    public VoiceRecordingMediaDto? Media { get; set; }

    public VoiceClipCoverageDto? Coverage { get; set; }

    public List<VoiceRecordingDto> Recordings { get; set; } = [];
}

public sealed class VoiceClipCoverageDto
{
    public long StartSample { get; set; }

    public long EndSample { get; set; }

    public int SampleRate { get; set; }

    public List<VoiceClipGapDto> Gaps { get; set; } = [];
}

public sealed class VoiceClipGapDto
{
    public long StartSample { get; set; }

    public long EndSample { get; set; }
}
