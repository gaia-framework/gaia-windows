using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Voice;
using System.Text.Json;

namespace GaiaDesktop.Shared.Services.Voice;
/// <summary>GAIA-owned task and recording read models; approvals use the canonical Run API.</summary>
public interface IVoiceSessionDataService
{
    Task<VoiceSessionPageDto> ListSessionsAsync(string conversationId, string? before = null, CancellationToken cancellationToken = default) => Task.FromResult(new VoiceSessionPageDto());

    Task DownloadArtifactAsync(string mediaId, CancellationToken cancellationToken = default) => throw new NotSupportedException("Task artifact downloads are unavailable.");

    Task<string> UploadImageAsync(string sessionId, string dataUrl, CancellationToken cancellationToken = default) => throw new NotSupportedException("Voice image uploads are unavailable.");

    Task<JsonElement?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default) => Task.FromResult<JsonElement?>(null);

    async Task<VoiceSessionSnapshotDto?> GetSessionSnapshotAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var saved = await GetSessionAsync(sessionId, cancellationToken);

        return saved is { } value ? VoiceSessionSnapshotDto.FromJson(value) : null;
    }

    Task<VoiceRecordingsDto> GetRecordingsAsync(string sessionId, CancellationToken cancellationToken = default);

    Task PlayRecordingAsync(string sessionId, string recordingId, CancellationToken cancellationToken = default);

    Task PlayRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default);

    Task ExportRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default);

    void StopReplay();

    Task<RunRecoveryResponseDto> GetTaskAsync(string runId, CancellationToken cancellationToken = default);

    Task<RunResultResponseDto> GetTaskResultAsync(string runId, CancellationToken cancellationToken = default);

    Task DecideApprovalAsync(
        string runId,
        string approvalId,
        bool approved,
        CancellationToken cancellationToken = default);

    Task AnswerClarificationAsync(
        VoiceClarificationContextDto context,
        string text,
        string commandId,
        CancellationToken cancellationToken = default) => throw new NotSupportedException("Voice clarification is unavailable.");

    string? GetPendingClarification(string runId) => null;

    bool TryMarkClarification(string runId, string identity) => false;

    bool TryMarkClarification(string runId, string identity, string commandId) => TryMarkClarification(runId, identity);

    string? GetPendingClarificationCommandId(string runId) => null;

    void ClearClarification(string runId, string identity)
    {
    }

    Task CancelTaskAsync(string runId, CancellationToken cancellationToken = default);

    string? GetPendingApprovalDecision(string runId);

    bool TryMarkApprovalDecision(string runId, string approvalId);

    void ClearApprovalDecision(string runId, string approvalId);
}
