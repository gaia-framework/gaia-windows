using Gaia.Sdk.ConnectedDevices;
using Gaia.Sdk.Core;
using Gaia.Sdk.RealtimeMedia;
using GaiaDesktop.Services.ConnectedDevices;
using Gaia.Sdk.Contracts.Models.RealtimeMedia;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;
using System.Net;
using System.Text.Json;

namespace GaiaDesktop.Tests;

public sealed class RealtimeMediaParityTests
{
    [Fact]
    public async Task PublisherWithoutAdvertisedSourceRemainsVisibleWithDisabledStart()
    {
        using var fixture = new Fixture();
        fixture.Override = request => request.RequestUri!.AbsolutePath == "/connected-devices"
            ? Task.FromResult(Fixture.Json(new { devices = new[] { new { id = "camera", status = "online", components = new[] { new { id = "publisher", role = "realtime_media_publisher", status = "degraded" } } } } }))
            : null;

        await fixture.ViewModel.RefreshAsync();
        var row = Assert.Single(fixture.ViewModel.Sources);
        Assert.False(row.CanStart);
        Assert.Contains("not advertised", row.StartBlocker, StringComparison.Ordinal);
        await fixture.ViewModel.StartAsync(row);
        Assert.All(fixture.Requests, request => Assert.Equal("GET", request.Method));
    }

    [Theory]
    [InlineData("offline", "whip", "offline")]
    [InlineData("online", "rtsp", "WHIP")]
    public void UnavailableSourceExplainsWhyItCannotStart(string status, string publisherMode, string reason)
    {
        var row = new RealtimeMediaSourceViewModel("device", "camera");
        row.Update(new() { Id = "device", Status = status },
            new() { SourceId = "camera", PublisherModes = [publisherMode], Profiles = [new() { Id = "preview" }] },
            null, new() { Enabled = true, Ready = true });
        Assert.False(row.CanStart);
        Assert.Contains(reason, row.StartBlocker, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentStatusReadsOverlapAndDisposePreventsLateResults(bool dispose)
    {
        using var fixture = new Fixture { SessionState = "live" };
        var recordings = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var analyses = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Override = request => request.RequestUri!.AbsolutePath switch
        {
            "/realtime-media/sessions/session-1/recordings" => recordings.Task,
            "/realtime-media/sessions/session-1/analyses" => analyses.Task,
            _ => null,
        };
        var refresh = fixture.ViewModel.RefreshAsync();
        Assert.Contains(fixture.Requests, request => request.Path.EndsWith("/recordings", StringComparison.Ordinal));
        Assert.Contains(fixture.Requests, request => request.Path.EndsWith("/analyses", StringComparison.Ordinal));
        recordings.SetResult(Fixture.Json(new { recordings = Array.Empty<object>() }));
        Assert.False(refresh.IsCompleted);
        if (dispose) fixture.ViewModel.Dispose();
        analyses.SetResult(Fixture.Json(new { analyses = Array.Empty<object>() }));
        await refresh;
        Assert.Empty(fixture.ViewModel.Error);
        if (dispose) Assert.Empty(fixture.ViewModel.Sources);
        else Assert.Single(fixture.ViewModel.Sources);
        Assert.All(fixture.Requests, request => Assert.Equal("GET", request.Method));
    }

    [Fact]
    public async Task SuccessfulRefreshClearsOnlyTheRecoveredRefreshFailure()
    {
        using var fixture = new Fixture { SessionState = "live" };
        fixture.Override = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        await fixture.ViewModel.RefreshAsync();
        Assert.Contains("Could not refresh", fixture.ViewModel.Error, StringComparison.Ordinal);
        fixture.Override = null;
        await fixture.ViewModel.RefreshAsync();
        Assert.Empty(fixture.ViewModel.Error);
        Assert.True(Assert.Single(fixture.ViewModel.Sources).CanView);
        Assert.All(fixture.Requests, request => Assert.Equal("GET", request.Method));
    }

    [Fact]
    public async Task SuccessfulRefreshDoesNotDismissAnUncertainCameraOperation()
    {
        using var fixture = new Fixture();
        await fixture.ViewModel.RefreshAsync();
        fixture.Override = request => request.Method == HttpMethod.Post
            ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)) : null;
        await fixture.ViewModel.StartAsync(Assert.Single(fixture.ViewModel.Sources));
        var operationError = fixture.ViewModel.Error;
        Assert.Contains("could not be confirmed", operationError, StringComparison.Ordinal);
        fixture.Override = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        await fixture.ViewModel.RefreshAsync();
        Assert.Equal(operationError, fixture.ViewModel.Error);
        fixture.Override = null;
        await fixture.ViewModel.RefreshAsync();
        Assert.Equal(operationError, fixture.ViewModel.Error);
        Assert.Single(fixture.Requests, request => request.Method == "POST");
    }

    [Fact]
    public async Task RestoresDurableSessionRecordingAndAnalysisWithoutStartingAnything()
    {
        using var fixture = new Fixture();
        fixture.SessionState = "live";
        fixture.RecordingState = "finalizing";
        fixture.AnalysisState = "running";
        await fixture.ViewModel.RefreshAsync();
        var row = Assert.Single(fixture.ViewModel.Sources);
        Assert.Equal("session-1", row.Session?.Id);
        Assert.Equal("recording-1", row.Recording?.Id);
        Assert.Equal("conversation-1", row.Analysis?.ConversationId);
        Assert.Equal("run-1", row.Analysis?.RunId);
        Assert.True(row.CanView);
        Assert.False(row.CanStart);
        Assert.False(row.CanRecord);
        Assert.False(row.CanAnalyze);
        Assert.Equal(TimeSpan.FromSeconds(5), fixture.ViewModel.RefreshInterval);
        Assert.All(fixture.Requests, request => Assert.Equal("GET", request.Method));

        fixture.RecordingState = "ready";
        fixture.AnalysisState = "completed";
        await fixture.ViewModel.RefreshAsync();
        Assert.True(row.HasRecordingMedia);
        Assert.Equal("media-recording", row.Recording?.MediaId);
        Assert.True(row.HasAnalysisConversation);
        Assert.True(row.CanRecord);
        Assert.True(row.CanAnalyze);
    }

    [Fact]
    public async Task OfflineAndDegradedProviderPreventAcquisitionButNeverBlockShutdown()
    {
        using var fixture = new Fixture { DeviceStatus = "offline", SessionState = "live", RecordingState = "recording", Ready = false };
        await fixture.ViewModel.RefreshAsync();
        var row = Assert.Single(fixture.ViewModel.Sources);
        Assert.False(row.CanStart);
        Assert.False(row.CanAcquire);
        Assert.False(row.CanView);
        Assert.True(row.CanStop);
        Assert.True(row.CanFinishRecording);
        await fixture.ViewModel.FinishRecordingAsync(row);
        Assert.Equal("ready", row.Recording?.State);
        await fixture.ViewModel.StopAsync(row);
        await fixture.ViewModel.StopAsync(row);
        Assert.Equal("stopped", row.Session?.State);
        Assert.Equal(2, fixture.Requests.Count(request => request.Path == "/realtime-media/sessions/session-1/stop"));
        Assert.DoesNotContain(fixture.Requests, request => request.Path.Contains("viewer-grants", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StartIsSingleFlightAndUncertainRetryKeepsTheExactIdempotencyKey()
    {
        using var fixture = new Fixture();
        await fixture.ViewModel.RefreshAsync();
        var row = Assert.Single(fixture.ViewModel.Sources);
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Override = request => request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/realtime-media/sessions" ? pending.Task : null;
        var first = fixture.ViewModel.StartAsync(row);
        await fixture.ViewModel.StartAsync(row);
        Assert.True(row.IsBusy);
        Assert.False(row.CanChooseProfile);
        Assert.Single(fixture.Requests, request => request.Method == "POST");
        pending.SetResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
        await first;
        Assert.NotNull(row.PendingStart);
        Assert.NotEmpty(fixture.ViewModel.Error);

        fixture.Override = null;
        await fixture.ViewModel.StartAsync(row);
        var bodies = fixture.Requests.Where(request => request.Method == "POST").Select(request => request.Body).ToArray();
        Assert.Equal(2, bodies.Length);
        Assert.Equal(bodies[0], bodies[1]);
        using var body = JsonDocument.Parse(bodies[0]);
        Assert.Equal("720p15", body.RootElement.GetProperty("profileId").GetString());
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("idempotencyKey").GetString()));
        Assert.Null(row.PendingStart);
        Assert.Equal("live", row.Session?.State);
    }

    [Fact]
    public async Task RecoveringAnUncertainStartAllowsAFreshKeyAfterTheSessionEnds()
    {
        using var fixture = new Fixture();
        await fixture.ViewModel.RefreshAsync();
        var row = Assert.Single(fixture.ViewModel.Sources);
        fixture.Override = request => request.Method == HttpMethod.Post
            ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)) : null;
        await fixture.ViewModel.StartAsync(row);
        Assert.NotNull(row.PendingStart);
        fixture.Override = null;
        fixture.SessionState = "live";
        await fixture.ViewModel.RefreshAsync();
        Assert.Null(row.PendingStart);
        fixture.SessionState = "expired";
        await fixture.ViewModel.RefreshAsync();
        await fixture.ViewModel.StartAsync(row);
        var bodies = fixture.Requests.Where(request => request.Method == "POST").Select(request => request.Body).ToArray();
        Assert.Equal(2, bodies.Length);
        Assert.NotEqual(bodies[0], bodies[1]);
    }

    [Theory]
    [InlineData("/realtime-media/capabilities")]
    [InlineData("/connected-devices")]
    public async Task DisposingDuringPollCancelsLateRefreshAndDoesNotStopPublisherOrRecording(string blockedPath)
    {
        using var fixture = new Fixture { SessionState = "live", RecordingState = "recording" };
        await fixture.ViewModel.RefreshAsync();
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Override = request => request.RequestUri!.AbsolutePath == blockedPath ? pending.Task : null;
        var poll = fixture.ViewModel.PollAsync();
        Assert.False(poll.IsCompleted);
        Assert.Equal(blockedPath, fixture.Requests[^1].Path);
        var requestsBeforeDisposal = fixture.Requests.Count;

        fixture.ViewModel.Dispose();
        pending.SetResult(blockedPath == "/connected-devices"
            ? Fixture.Json(new { devices = Array.Empty<object>() })
            : Fixture.Json(new { enabled = true, ready = true, visionEnabled = true }));
        await poll.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(requestsBeforeDisposal, fixture.Requests.Count);
        Assert.Empty(fixture.ViewModel.Sources);
        Assert.Empty(fixture.ViewModel.Error);
        Assert.All(fixture.Requests, request => Assert.Equal("GET", request.Method));
    }

    [Fact]
    public async Task LeavingDuringSnapshotEndsPollingAndIgnoresLateResults()
    {
        using var fixture = new Fixture { SessionState = "live" };
        await fixture.ViewModel.RefreshAsync();
        var row = Assert.Single(fixture.ViewModel.Sources);
        var poll = fixture.ViewModel.PollAsync();
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Override = request => request.Method == HttpMethod.Post ? pending.Task : null;
        var snapshot = fixture.ViewModel.SnapshotAsync(row);
        Assert.True(row.IsBusy);

        fixture.ViewModel.Dispose();
        pending.SetResult(Fixture.Json(new { mediaId = "late-snapshot", mimeType = "image/jpeg" }));
        await Task.WhenAll(poll, snapshot).WaitAsync(TimeSpan.FromSeconds(5));
        await fixture.ViewModel.StopAsync(row);

        Assert.False(row.IsBusy);
        Assert.False(row.HasSnapshot);
        Assert.Empty(fixture.ViewModel.Sources);
        Assert.Empty(fixture.ViewModel.Error);
        var action = Assert.Single(fixture.Requests, request => request.Method == "POST");
        Assert.Equal("/realtime-media/sessions/session-1/snapshots", action.Path);
    }

    [Fact]
    public async Task StaleRefreshCannotOverwriteAMutation()
    {
        using var fixture = new Fixture();
        await fixture.ViewModel.RefreshAsync();
        var row = Assert.Single(fixture.ViewModel.Sources);
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Override = request => request.RequestUri!.AbsolutePath == "/realtime-media/sessions" && request.Method == HttpMethod.Get ? pending.Task : null;
        var refresh = fixture.ViewModel.RefreshAsync();
        await fixture.ViewModel.StartAsync(row);
        pending.SetResult(Fixture.Json(new { sessions = Array.Empty<object>() }));
        await refresh;
        Assert.Equal("live", row.Session?.State);
        Assert.False(row.CanStart);
    }

    [Fact]
    public async Task SnapshotAndAnalysisUseTheExistingSessionAndSafeDefaults()
    {
        using var fixture = new Fixture { SessionState = "live" };
        await fixture.ViewModel.RefreshAsync();
        var row = Assert.Single(fixture.ViewModel.Sources);
        await fixture.ViewModel.SnapshotAsync(row);
        Assert.Equal("media-snapshot", row.SnapshotMediaId);
        fixture.ViewModel.AnalysisPrompt = "  Describe this scene.  ";
        await fixture.ViewModel.AnalyzeAsync(row);
        Assert.Equal("analysis-1", row.Analysis?.Id);
        Assert.Equal("conversation-1", row.Analysis?.ConversationId);
        var analysis = Assert.Single(fixture.Requests, request => request.Method == "POST" && request.Path.EndsWith("/analyses", StringComparison.Ordinal));
        using var body = JsonDocument.Parse(analysis.Body);
        Assert.Equal(3, body.RootElement.GetProperty("frameCount").GetInt32());
        Assert.False(body.RootElement.GetProperty("retainEvidence").GetBoolean());
        Assert.Equal("Describe this scene.", body.RootElement.GetProperty("prompt").GetString());
        Assert.DoesNotContain(fixture.Requests, request => request.Path.Contains("viewer-grants", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task InvalidAnalysisPromptNeverStartsAnAnalysis(string prompt)
    {
        using var fixture = new Fixture { SessionState = "live" };
        await fixture.ViewModel.RefreshAsync();
        fixture.ViewModel.AnalysisPrompt = prompt;
        await fixture.ViewModel.AnalyzeAsync(Assert.Single(fixture.ViewModel.Sources));
        Assert.All(fixture.Requests, request => Assert.Equal("GET", request.Method));
        Assert.NotEmpty(fixture.ViewModel.Error);
    }

    [Fact]
    public async Task SdkUsesTypedDurationAndBoundsStatusQueries()
    {
        using var fixture = new Fixture();
        await fixture.Client.StartRecordingAsync("session-1", new StartRealtimeMediaRecordingRequest(15));
        await fixture.Client.ListRecordingsAsync("session-1", 1000);
        await fixture.Client.ListAnalysesAsync("session-1", -10);
        var recording = Assert.Single(fixture.Requests, request => request.Method == "POST");
        Assert.Contains("\"durationSeconds\":15", recording.Body, StringComparison.Ordinal);
        Assert.Contains(fixture.Requests, request => request.Query == "?limit=100");
        Assert.Contains(fixture.Requests, request => request.Query == "?limit=1");
    }

    [Fact]
    public async Task SdkKeepsAnalysisConversationWhenRunHasNotStarted()
    {
        using var fixture = new Fixture();
        fixture.Override = _ => Task.FromResult(Fixture.Json(new { id = "analysis-1", sessionId = "session-1", state = "queued", conversationId = "conversation-1", runId = (string?)null }));
        var analysis = await fixture.Client.GetAnalysisAsync("analysis-1");
        Assert.Equal("conversation-1", analysis.ConversationId);
        Assert.Null(analysis.RunId);
        Assert.Equal("queued", analysis.State);
    }

    [Fact]
    public async Task DisabledDeploymentAndRevokedDevicesDoNotExposeStart()
    {
        using var fixture = new Fixture { Enabled = false };
        await fixture.ViewModel.RefreshAsync();
        Assert.False(Assert.Single(fixture.ViewModel.Sources).CanStart);
        Assert.Contains("disabled", fixture.ViewModel.Status, StringComparison.Ordinal);
        fixture.Enabled = true;
        fixture.DeviceStatus = "revoked";
        await fixture.ViewModel.RefreshAsync();
        Assert.Empty(fixture.ViewModel.Sources);
    }

    private sealed class Fixture : IDisposable
    {
        private static readonly string[] PublisherModes = ["whip"];
        private readonly HttpClient _http;
        public bool Enabled { get; set; } = true;
        public bool Ready { get; set; } = true;
        public string DeviceStatus { get; set; } = "online";
        public string? SessionState { get; set; }
        public string? RecordingState { get; set; }
        public string? AnalysisState { get; set; }
        public Func<HttpRequestMessage, Task<HttpResponseMessage>?>? Override { get; set; }
        public List<Request> Requests { get; } = new();
        public RealtimeMediaClient Client { get; }
        public RealtimeMediaFleetViewModel ViewModel { get; }
        public Fixture()
        {
            _http = new HttpClient(new Handler(Respond));
            Client = new RealtimeMediaClient(_http, new Endpoint(), new Token(), new Refresh());
            var devices = new ConnectedDevicesService(new ConnectedDevicesClient(_http, new Endpoint(), new Token(), new Refresh()));
            ViewModel = new RealtimeMediaFleetViewModel(Client, devices);
        }
        private async Task<HttpResponseMessage> Respond(HttpRequestMessage request)
        {
            var uri = request.RequestUri!;
            Requests.Add(new Request(request.Method.Method, uri.AbsolutePath, uri.Query, request.Content == null ? "" : await request.Content.ReadAsStringAsync()));
            var overridden = Override?.Invoke(request);
            if (overridden != null) return await overridden;
            var path = uri.AbsolutePath;
            if (path == "/realtime-media/capabilities") return Json(new { enabled = Enabled, ready = Ready, visionEnabled = true });
            if (path == "/connected-devices") return Json(new { devices = new[] { new { id = "device-1", label = "Trixie", status = DeviceStatus, realtimeMediaSources = new[] { new { sourceId = "pi-camera-realtime", publisherModes = PublisherModes, profiles = new[] { new { id = "720p15", kind = "video", width = 1280, height = 720, framesPerSecond = 15 } } } } } } });
            if (path == "/realtime-media/sessions" && request.Method == HttpMethod.Post) { SessionState = "live"; return Json(Session()); }
            if (path == "/realtime-media/sessions") return Json(new { sessions = SessionState == null ? Array.Empty<object>() : [Session()] });
            if (path == "/realtime-media/sessions/session-1/stop") { SessionState = "stopped"; return Json(Session()); }
            if (path.EndsWith("/snapshots", StringComparison.Ordinal)) return Json(new { mediaId = "media-snapshot", mimeType = "image/jpeg" });
            if (path.EndsWith("/recordings", StringComparison.Ordinal) && request.Method == HttpMethod.Post) { RecordingState = "recording"; return Json(Recording()); }
            if (path == "/realtime-media/recordings/recording-1/stop") { RecordingState = "ready"; return Json(Recording()); }
            if (path.EndsWith("/recordings", StringComparison.Ordinal)) return Json(new { recordings = RecordingState == null ? Array.Empty<object>() : [Recording()] });
            if (path.EndsWith("/analyses", StringComparison.Ordinal) && request.Method == HttpMethod.Post) { AnalysisState = "queued"; return Json(Analysis()); }
            if (path.EndsWith("/analyses", StringComparison.Ordinal)) return Json(new { analyses = AnalysisState == null ? Array.Empty<object>() : [Analysis()] });
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        private object Session() => new { id = "session-1", deviceId = "device-1", sourceId = "pi-camera-realtime", profileId = "720p15", state = SessionState, revision = 1, maximumEndsAt = DateTimeOffset.UtcNow.AddMinutes(10), updatedAt = DateTimeOffset.UtcNow };
        private object Recording() => new { id = "recording-1", sessionId = "session-1", state = RecordingState, mediaId = RecordingState == "ready" ? "media-recording" : null, createdAt = DateTimeOffset.UtcNow };
        private object Analysis() => new { id = "analysis-1", sessionId = "session-1", state = AnalysisState, conversationId = "conversation-1", runId = AnalysisState == "queued" ? null : "run-1", createdAt = DateTimeOffset.UtcNow };
        public static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value)) };
        public void Dispose() { ViewModel.Dispose(); _http.Dispose(); }
    }
    private sealed record Request(string Method, string Path, string Query, string Body);
    private sealed class Endpoint : IGaiaEndpointProvider { public string ApiBaseUrl => "https://gaia.test"; }
    private sealed class Token : IGaiaTokenProvider { public string? GetAccessToken() => "test-token"; }
    private sealed class Refresh : IGaiaAuthRefreshHandler { public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null); }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => callback(request);
    }
}
