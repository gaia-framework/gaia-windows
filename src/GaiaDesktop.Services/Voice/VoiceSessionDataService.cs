using Gaia.Sdk.Runs;
using Gaia.Sdk.Voice;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Voice;
using GaiaDesktop.Shared.Services.Audio;
using GaiaDesktop.Shared.Services.Voice;
using System.Text.Json;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Files;
using GaiaDesktop.Shared.Services.Media;
using GaiaDesktop.Shared.Models.Files;

namespace GaiaDesktop.Services.Voice;

public sealed class VoiceSessionDataService(
    IVoiceClient voice,
    IRunsClient runs,
    IAudioMediaPlayerService player,
    IUserSettingsService settings,
    IFileService files,
    IMediaService media,
    IFileDownloadService downloads,
    IVoiceCallCoordinator calls) : IVoiceSessionDataService
{
    private readonly System.Threading.Lock decisionGate = new();
    private CancellationTokenSource? replay;

    public Task<VoiceSessionPageDto> ListSessionsAsync(string conversationId, string? before = null, CancellationToken cancellationToken = default) => voice.ListSessionsAsync(conversationId, before, cancellationToken);

    public async Task DownloadArtifactAsync(string mediaId, CancellationToken cancellationToken = default)
    {
        var current = await media.GetAsync(mediaId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        await downloads.DownloadFilesToFolderAsync([new FileDownloadRequest(current.SignedUrl, current.FileName, current.MimeType)]);
    }

    public Task<string> UploadImageAsync(string sessionId, string dataUrl, CancellationToken cancellationToken = default) => voice.UploadImageAsync(sessionId, dataUrl, cancellationToken);

    public async Task<JsonElement?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default) => await voice.GetSessionAsync(sessionId, cancellationToken);

    public async Task<VoiceSessionSnapshotDto?> GetSessionSnapshotAsync(string sessionId, CancellationToken cancellationToken = default) => await voice.GetSessionSnapshotAsync(sessionId, cancellationToken);

    public Task<VoiceRecordingsDto> GetRecordingsAsync(string sessionId, CancellationToken cancellationToken = default) => voice.GetRecordingsAsync(sessionId, cancellationToken);

    public async Task PlayRecordingAsync(string sessionId, string recordingId, CancellationToken cancellationToken = default)
    {
        StopReplay();

        using var playback = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (!calls.TryAcquireReplay(playback, () =>
        {
            playback.Cancel();
            player.Stop();
        }))
            throw new InvalidOperationException("End the active voice call before replaying saved audio.");

        replay = playback;

        try
        {
            await PlaySegmentAsync(sessionId, recordingId, playback.Token);
        }
        finally
        {
            calls.ReleaseReplay(playback);

            if (ReferenceEquals(replay, playback))
                replay = null;
        }
    }

    private async Task PlaySegmentAsync(string sessionId, string recordingId, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(await voice.DownloadRecordingAsync(sessionId, recordingId, cancellationToken), writable: false);
        cancellationToken.ThrowIfCancellationRequested();
        await player.PlayAudioAsync(stream, "audio/wav", cancellationToken);
    }

    public async Task PlayRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default)
    {
        StopReplay();

        using var playback = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (!calls.TryAcquireReplay(playback, () =>
        {
            playback.Cancel();
            player.Stop();
        }))
            throw new InvalidOperationException("End the active voice call before replaying saved audio.");

        replay = playback;

        try
        {
            var segments = (await voice.GetRecordingsAsync(sessionId, playback.Token)).Recordings.Where(item => item.Kind == kind && item.MediaId != null && item.Status is "available" or "partial").OrderBy(item => item.Epoch).ThenBy(item => item.Index).ToArray();

            foreach (var segment in segments)
                await PlaySegmentAsync(sessionId, segment.Id, playback.Token);
        }
        finally
        {
            calls.ReleaseReplay(playback);

            if (ReferenceEquals(replay, playback))
                replay = null;
        }
    }

    public Task ExportRecordingsAsync(string sessionId, string kind, CancellationToken cancellationToken = default) => files.SaveStreamToFileAsync($"gaia-voice-{kind}", ".zip", (stream, token) => voice.ExportRecordingsAsync(sessionId, kind, stream, token), cancellationToken);

    public void StopReplay()
    {
        replay?.Cancel();
        replay = null;
        player.Stop();
    }

    public Task<RunRecoveryResponseDto> GetTaskAsync(string runId, CancellationToken cancellationToken = default) => runs.GetRunRecoveryAsync(runId, cancellationToken);

    public Task<RunResultResponseDto> GetTaskResultAsync(string runId, CancellationToken cancellationToken = default) => runs.GetRunResultAsync(runId, cancellationToken);

    public Task DecideApprovalAsync(
        string runId,
        string approvalId,
        bool approved,
        CancellationToken cancellationToken = default) => approved ? runs.ApproveRunApprovalAsync(runId, approvalId, cancellationToken) : runs.RejectRunApprovalAsync(runId, approvalId, cancellationToken);

    public Task AnswerClarificationAsync(
        VoiceClarificationContextDto context,
        string text,
        string commandId,
        CancellationToken cancellationToken = default) => runs.AnswerVoiceClarificationAsync(context, text, commandId, cancellationToken);

    private sealed record ClarificationSubmission(string Identity, string? CommandId);

    private ClarificationSubmission? ReadClarification(string runId)
    {
        var value = settings.Get($"Voice.PendingClarification.{runId}", "");

        if (string.IsNullOrEmpty(value))
            return null;

        if (!value.StartsWith('{'))
            return new(value, null);

        try
        {
            return JsonSerializer.Deserialize<ClarificationSubmission>(value) ?? new(value, null);
        }
        catch (JsonException)
        {
            return new(value, null);
        }
    }

    public string? GetPendingClarification(string runId) => ReadClarification(runId)?.Identity;

    public string? GetPendingClarificationCommandId(string runId) => ReadClarification(runId)?.CommandId;

    public bool TryMarkClarification(string runId, string identity) => MarkClarification(runId, identity, null);

    public bool TryMarkClarification(string runId, string identity, string commandId) => MarkClarification(runId, identity, commandId);

    private bool MarkClarification(string runId, string identity, string? commandId)
    {
        lock (decisionGate)
        {
            if (GetPendingClarification(runId) != null)
                return false;

            settings.Set($"Voice.PendingClarification.{runId}", JsonSerializer.Serialize(new ClarificationSubmission(identity, commandId)));

            return true;
        }
    }

    public void ClearClarification(string runId, string identity)
    {
        lock (decisionGate)
            if (GetPendingClarification(runId) == identity)
                settings.Set($"Voice.PendingClarification.{runId}", "");
    }

    public Task CancelTaskAsync(string runId, CancellationToken cancellationToken = default) => runs.CancelRunAsync(runId, cancellationToken);

    public string? GetPendingApprovalDecision(string runId)
    {
        var value = settings.Get($"Voice.PendingApproval.{runId}", "");

        return string.IsNullOrEmpty(value) ? null : value;
    }

    public bool TryMarkApprovalDecision(string runId, string approvalId)
    {
        lock (decisionGate)
        {
            if (GetPendingApprovalDecision(runId) != null)
                return false;

            // Persist before posting. A failed response cannot cause a repeat after navigation or restart.
            settings.Set($"Voice.PendingApproval.{runId}", approvalId);

            return true;
        }
    }

    public void ClearApprovalDecision(string runId, string approvalId)
    {
        lock (decisionGate)
            if (GetPendingApprovalDecision(runId) == approvalId)
                settings.Set($"Voice.PendingApproval.{runId}", "");
    }
}
