using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using System.Text.Json;

namespace Gaia.Sdk.Voice;

public interface IVoiceClient
{
    Task<VoiceEntryReplayDto> GetEntryReplayAsync(string sessionId, string entryId, CancellationToken cancellationToken = default) => throw new NotSupportedException("Message replay is unavailable.");

    Task<byte[]> DownloadEntryReplayAsync(VoiceEntryReplayDto replay, CancellationToken cancellationToken = default) => throw new NotSupportedException("Message replay is unavailable.");

    Task<VoiceSessionPageDto> ListSessionsAsync(string conversationId, string? before = null, CancellationToken cancellationToken = default);

    Task<string> UploadImageAsync(string sessionId, string dataUrl, CancellationToken cancellationToken = default);

    Task<byte[]> DownloadRecordingAsync(string sessionId, string recordingId, CancellationToken cancellationToken = default);

    Task ExportRecordingsAsync(
        string sessionId,
        string kind,
        Stream destination,
        CancellationToken cancellationToken = default);

    Task<VoiceCatalogDto> GetModelsAsync(CancellationToken cancellationToken = default);

    Task<VoiceRecordingsDto> GetRecordingsAsync(string sessionId, CancellationToken cancellationToken = default);

    Task<JsonElement> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    async Task<VoiceSessionSnapshotDto> GetSessionSnapshotAsync(string sessionId, CancellationToken cancellationToken = default) => VoiceSessionSnapshotDto.FromJson(await GetSessionAsync(sessionId, cancellationToken));

    Task<ILiveVoiceSession> ConnectAsync(
        VoiceModelDto model,
        string conversationId,
        string? recoverSessionId = null,
        CancellationToken cancellationToken = default);
}
