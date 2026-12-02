using Gaia.Sdk.Contracts.Models.RealtimeMedia;

namespace Gaia.Sdk.Contracts.Services.ConnectedDevices;

public interface IRealtimeMediaService
{
    Task<RealtimeMediaCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default);
    Task<RealtimeMediaSession> CreateSessionAsync(CreateRealtimeMediaSessionRequest request, CancellationToken cancellationToken = default);
    Task<RealtimeMediaSession> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RealtimeMediaSession>> ListSessionsAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<RealtimeMediaSession> StopSessionAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<RealtimeMediaViewerGrant> CreateViewerGrantAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<RealtimeMediaRecording> StartRecordingAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<RealtimeMediaRecording> StartRecordingAsync(string sessionId, StartRealtimeMediaRecordingRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RealtimeMediaRecording>> ListRecordingsAsync(string sessionId, int limit = 50, CancellationToken cancellationToken = default);
    Task<RealtimeMediaRecording> GetRecordingAsync(string recordingId, CancellationToken cancellationToken = default);
    Task<RealtimeMediaRecording> StopRecordingAsync(string recordingId, CancellationToken cancellationToken = default);
    Task<RealtimeMediaSnapshot> CaptureSnapshotAsync(string sessionId, CancellationToken cancellationToken = default);
    Task<RealtimeMediaAnalysis> AnalyzeAsync(string sessionId, AnalyzeRealtimeMediaRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RealtimeMediaAnalysis>> ListAnalysesAsync(string sessionId, int limit = 50, CancellationToken cancellationToken = default);
    Task<RealtimeMediaAnalysis> GetAnalysisAsync(string analysisId, CancellationToken cancellationToken = default);
}
