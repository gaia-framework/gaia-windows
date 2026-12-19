using Gaia.Sdk.Contracts.Dto.Voice;

namespace Gaia.Sdk.Contracts.Services.Voice;

public interface ILiveVoiceSession : IRealtimeVoiceSession
{
    string? SessionId { get; }

    /// <summary>Offers a single JPEG to a ready, video-capable Live call. Busy or early frames are dropped without retry.</summary>
    Task SendVideoFrameAsync(ReadOnlyMemory<byte> jpeg, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This voice connection does not accept camera frames.");

    /// <summary>Offer each encoded Annex B access unit in order. Start with an IDR including SPS and PPS.</summary>
    Task SendVideoAccessUnitAsync(ReadOnlyMemory<byte> h264, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This voice connection does not accept video streams.");

    Task MediaReadyAsync(int mediaGeneration, CancellationToken cancellationToken = default) => throw new NotSupportedException("This connection has no RTC media adapter.");

    Task ReportRtcPlaybackAsync(VoiceRtcPlaybackReport report, CancellationToken cancellationToken = default) => throw new NotSupportedException("This connection has no RTC media adapter.");

    Task SendInputAsync(string text, IReadOnlyList<string> imageMediaIds, CancellationToken cancellationToken = default) => imageMediaIds.Count == 0 ? SendTextAsync(text, "openai", cancellationToken) : throw new NotSupportedException("This voice connection does not accept images.");

    Task SetMicrophoneMutedAsync(bool muted, CancellationToken cancellationToken = default);

    Task SetOutputMutedAsync(bool muted, CancellationToken cancellationToken = default);

    Task SetRecordingAsync(bool enabled, CancellationToken cancellationToken = default);

    Task ReportPlaybackAsync(VoicePlaybackReport report, CancellationToken cancellationToken = default);
}

/// <summary>Connection replacement is separate from the durable call and its accepted tasks.</summary>
public interface IRecoveringLiveVoiceSession : ILiveVoiceSession
{
    event Action? Recovering;

    Task RecoverMediaAsync() => throw new NotSupportedException("Media recovery is unavailable.");
}
