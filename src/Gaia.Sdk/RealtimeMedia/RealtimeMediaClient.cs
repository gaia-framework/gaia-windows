using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Models.RealtimeMedia;
using System.Globalization;

namespace Gaia.Sdk.RealtimeMedia;

public sealed class RealtimeMediaClient : GaiaApiClient, IRealtimeMediaClient
{
    public RealtimeMediaClient(HttpClient httpClient, IGaiaEndpointProvider endpointProvider, IGaiaTokenProvider tokenProvider, IGaiaAuthRefreshHandler refreshHandler)
        : base(httpClient, endpointProvider, tokenProvider, refreshHandler) { }

    public Task<RealtimeMediaCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        GetJsonAsync<RealtimeMediaCapabilities>("/realtime-media/capabilities", cancellationToken);

    public Task<RealtimeMediaSession> CreateSessionAsync(CreateRealtimeMediaSessionRequest request, CancellationToken cancellationToken = default) =>
        SendJsonAsync<RealtimeMediaSession>(HttpMethod.Post, "/realtime-media/sessions", request, cancellationToken);

    public Task<RealtimeMediaSession> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        GetJsonAsync<RealtimeMediaSession>($"/realtime-media/sessions/{Escape(sessionId)}", cancellationToken);

    public async Task<IReadOnlyList<RealtimeMediaSession>> ListSessionsAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        var bounded = Math.Max(1, Math.Min(limit, 100)).ToString(CultureInfo.InvariantCulture);
        var response = await GetJsonOrDefaultAsync<RealtimeMediaSessionListResponse>($"/realtime-media/sessions?limit={bounded}", cancellationToken);
        return response?.Sessions ?? new List<RealtimeMediaSession>();
    }

    public Task<RealtimeMediaSession> StopSessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        SendJsonAsync<RealtimeMediaSession>(HttpMethod.Post, $"/realtime-media/sessions/{Escape(sessionId)}/stop", null, cancellationToken);

    public Task<RealtimeMediaViewerGrant> CreateViewerGrantAsync(string sessionId, CancellationToken cancellationToken = default) =>
        SendJsonAsync<RealtimeMediaViewerGrant>(HttpMethod.Post, $"/realtime-media/sessions/{Escape(sessionId)}/viewer-grants", null, cancellationToken);

    public Task<RealtimeMediaRecording> StartRecordingAsync(string sessionId, CancellationToken cancellationToken = default) =>
        SendJsonAsync<RealtimeMediaRecording>(HttpMethod.Post, $"/realtime-media/sessions/{Escape(sessionId)}/recordings", null, cancellationToken);

    public Task<RealtimeMediaRecording> StartRecordingAsync(string sessionId, StartRealtimeMediaRecordingRequest request, CancellationToken cancellationToken = default) =>
        SendJsonAsync<RealtimeMediaRecording>(HttpMethod.Post, $"/realtime-media/sessions/{Escape(sessionId)}/recordings", request, cancellationToken);

    public async Task<IReadOnlyList<RealtimeMediaRecording>> ListRecordingsAsync(string sessionId, int limit = 50, CancellationToken cancellationToken = default)
    {
        var response = await GetJsonAsync<RecordingListResponse>($"/realtime-media/sessions/{Escape(sessionId)}/recordings?limit={Bounded(limit)}", cancellationToken);
        return response.Recordings;
    }

    public Task<RealtimeMediaAnalysis> AnalyzeAsync(string sessionId, AnalyzeRealtimeMediaRequest request, CancellationToken cancellationToken = default) =>
        SendJsonAsync<RealtimeMediaAnalysis>(HttpMethod.Post, $"/realtime-media/sessions/{Escape(sessionId)}/analyses", request, cancellationToken);

    public async Task<IReadOnlyList<RealtimeMediaAnalysis>> ListAnalysesAsync(string sessionId, int limit = 50, CancellationToken cancellationToken = default)
    {
        var response = await GetJsonAsync<AnalysisListResponse>($"/realtime-media/sessions/{Escape(sessionId)}/analyses?limit={Bounded(limit)}", cancellationToken);
        return response.Analyses;
    }

    public Task<RealtimeMediaAnalysis> GetAnalysisAsync(string analysisId, CancellationToken cancellationToken = default) =>
        GetJsonAsync<RealtimeMediaAnalysis>($"/realtime-media/analyses/{Escape(analysisId)}", cancellationToken);

    public Task<RealtimeMediaRecording> GetRecordingAsync(string recordingId, CancellationToken cancellationToken = default) =>
        GetJsonAsync<RealtimeMediaRecording>($"/realtime-media/recordings/{Escape(recordingId)}", cancellationToken);

    public Task<RealtimeMediaRecording> StopRecordingAsync(string recordingId, CancellationToken cancellationToken = default) =>
        SendJsonAsync<RealtimeMediaRecording>(HttpMethod.Post, $"/realtime-media/recordings/{Escape(recordingId)}/stop", null, cancellationToken);

    public Task<RealtimeMediaSnapshot> CaptureSnapshotAsync(string sessionId, CancellationToken cancellationToken = default) =>
        SendJsonAsync<RealtimeMediaSnapshot>(HttpMethod.Post, $"/realtime-media/sessions/{Escape(sessionId)}/snapshots", null, cancellationToken);

    private static string Escape(string value) => Uri.EscapeDataString(value);
    private static string Bounded(int value) => Math.Clamp(value, 1, 100).ToString(CultureInfo.InvariantCulture);
    private sealed class RecordingListResponse { public List<RealtimeMediaRecording> Recordings { get; set; } = new(); }
    private sealed class AnalysisListResponse { public List<RealtimeMediaAnalysis> Analyses { get; set; } = new(); }
    private sealed class RealtimeMediaSessionListResponse { public List<RealtimeMediaSession> Sessions { get; set; } = new(); }
}
