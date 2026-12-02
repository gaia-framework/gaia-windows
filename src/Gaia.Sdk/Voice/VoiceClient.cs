using Gaia.Sdk.Core;
using Gaia.Sdk.Authentication;
using Gaia.Sdk.Realtime;
using Gaia.Sdk.Contracts.Dto.Voice;
using Gaia.Sdk.Contracts.Services.Voice;
using Gaia.Sdk.Contracts.Services.Common;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

namespace Gaia.Sdk.Voice;

public sealed class VoiceClient : GaiaApiClient, IVoiceClient
{
    private readonly IGaiaEndpointProvider _endpoint;
    private readonly IGaiaTokenProvider _tokens;
    private readonly IRealtimeClient _legacy;
    private readonly HttpClient _http;
    private readonly WebSocketRenewalFactory _renewal;
    private readonly ILoggerService? _logger;

    public VoiceClient(
        HttpClient http,
        IGaiaEndpointProvider endpoint,
        IGaiaTokenProvider tokens,
        IGaiaAuthRefreshHandler refresh,
        IRealtimeClient legacy,
        ILoggerService? logger = null) : base(http, endpoint, tokens, refresh)
    {
        _logger = logger;
        _endpoint = endpoint;
        _tokens = tokens;
        _legacy = legacy;
        _http = http;
        _renewal = new(http, endpoint, tokens, refresh);
    }

    public async Task<VoiceCatalogDto> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await GetJsonAsync<VoiceCatalogDto>("/voice/models", cancellationToken);
            result.Models = result.Models.Where(model => model.Runtime == "realtime" || model.IsLive).ToList();

            return result;
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
        {
            var providers = await _legacy.GetProvidersAsync(cancellationToken);

            return new VoiceCatalogDto
            {
                Models = providers?.Providers.SelectMany(provider => provider.Models.Select(model => new VoiceModelDto { Id = $"{provider.Name}:{model.Id}", DisplayName = model.DisplayName, Provider = provider.Name, ProviderModel = model.Id, Voices = provider.Voices.ToList(), DefaultVoice = provider.DefaultVoice, Availability = new() { Configured = provider.Enabled }, Capabilities = new() { TextContext = true, AssistantRecording = true }, })).ToList() ?? new()
            };
        }
    }

    public Task<VoiceRecordingsDto> GetRecordingsAsync(string sessionId, CancellationToken cancellationToken = default) => GetVoiceSnapshotAsync<VoiceRecordingsDto>($"/voice/sessions/{Uri.EscapeDataString(sessionId)}/recordings", cancellationToken);

    public Task<JsonElement> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default) => GetVoiceSnapshotAsync<JsonElement>($"/voice/sessions/{Uri.EscapeDataString(sessionId)}", cancellationToken);

    public Task<VoiceSessionSnapshotDto> GetSessionSnapshotAsync(string sessionId, CancellationToken cancellationToken = default) => GetVoiceSnapshotAsync<VoiceSessionSnapshotDto>($"/voice/sessions/{Uri.EscapeDataString(sessionId)}", cancellationToken);

    // Snapshot polling can include long recording histories. Parse the response stream
    // without first allocating a complete byte buffer and a UTF-16 copy of the JSON.
    private async Task<T> GetVoiceSnapshotAsync<T>(string path, CancellationToken cancellationToken)
    {
        // ResponseHeadersRead ends HttpClient's timer at the headers. Keep the same
        // configured deadline through body parsing, together with caller cancellation.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        if (_http.Timeout != Timeout.InfiniteTimeSpan)
            deadline.CancelAfter(_http.Timeout);

        using var response = await SendAsync(token => CreateJsonRequest(HttpMethod.Get, path, null, token), HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        var value = await JsonSerializer.DeserializeAsync<T>(stream, GaiaJson.Options, deadline.Token).ConfigureAwait(false);

        return value ?? throw new InvalidOperationException($"Failed to deserialize response for {path}.");
    }

    public async Task<VoiceSessionPageDto> ListSessionsAsync(string conversationId, string? before = null, CancellationToken cancellationToken = default)
    {
        var path = $"/voice/sessions?conversationId={Uri.EscapeDataString(conversationId)}";

        if (before != null)
            path += $"&before={Uri.EscapeDataString(before)}";

        try
        {
            return await GetJsonAsync<VoiceSessionPageDto>(path, cancellationToken);
        }
        catch (GaiaApiException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
        {
            return new();
        }
    }

    public async Task<string> UploadImageAsync(string sessionId, string dataUrl, CancellationToken cancellationToken = default)
    {
        if (dataUrl.Length > 11_184_900)
            throw new ArgumentException("Use images up to 8 MiB.", nameof(dataUrl));

        var response = await SendJsonAsync<JsonElement>(HttpMethod.Post, $"/voice/sessions/{Uri.EscapeDataString(sessionId)}/images", new { dataUrl }, cancellationToken);

        return response.GetProperty("mediaId").GetString() ?? throw new IOException("Image upload returned no media identity.");
    }

    public Task<VoiceEntryReplayDto> GetEntryReplayAsync(string sessionId, string entryId, CancellationToken cancellationToken = default) => GetJsonAsync<VoiceEntryReplayDto>($"/voice/sessions/{Uri.EscapeDataString(sessionId)}/entries/{Uri.EscapeDataString(entryId)}/replay", cancellationToken);

    public Task<byte[]> DownloadEntryReplayAsync(VoiceEntryReplayDto replay, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(replay);

        if (replay.Scope != "message" || replay.Status is not ("available" or "partial") || replay.Media == null || replay.MediaId != replay.Media.MediaId)
            throw new InvalidOperationException("The original recording is unavailable.");

        return DownloadMediaAsync(replay.Media.Url, cancellationToken);
    }

    public async Task<byte[]> DownloadRecordingAsync(string sessionId, string recordingId, CancellationToken cancellationToken = default)
    {
        // Resolve a fresh URL by canonical recording identity on every playback.
        var recording = (await GetRecordingsAsync(sessionId, cancellationToken)).Recordings.Single(item => item.Id == recordingId);

        if (recording.Media == null)
            throw new InvalidOperationException("This recording is still finalizing or unavailable.");

        return await DownloadMediaAsync(recording.Media.Url, cancellationToken);
    }

    private async Task<byte[]> DownloadMediaAsync(string url, CancellationToken cancellationToken)
    {
        var api = new Uri(_endpoint.ApiBaseUrl);
        var uri = new Uri(api, url);

        if ((uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Invalid media URL.");

        var local = uri.GetLeftPart(UriPartial.Authority) == api.GetLeftPart(UriPartial.Authority);
        using var response = local ? await SendAsync(token =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            ApplyBearer(request, token);

            return request;
        }, HttpCompletionOption.ResponseHeadersRead, cancellationToken) : await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        const int maximum = 6_000_000; // One bounded 60-second stereo segment, never an entire call.

        if (response.Content.Headers.ContentLength > maximum)
            throw new InvalidOperationException("Recording segment exceeds the size limit.");

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[16_384];
        int read;

        while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (output.Length + read > maximum)
                throw new InvalidOperationException("Recording segment exceeds the size limit.");

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return output.ToArray();
    }

    public async Task ExportRecordingsAsync(
        string sessionId,
        string kind,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        if (kind is not ("full_call" or "assistant"))
            throw new ArgumentException("Invalid recording selection.", nameof(kind));

        var uri = new Uri(new Uri(_endpoint.ApiBaseUrl.TrimEnd('/') + "/"), $"voice/sessions/{Uri.EscapeDataString(sessionId)}/recordings/export?kind={kind}");
        using var response = await SendAsync(token =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            ApplyBearer(request, token);

            return request;
        }, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await input.CopyToAsync(destination, 65_536, cancellationToken);
    }

    public async Task<ILiveVoiceSession> ConnectAsync(
        VoiceModelDto model,
        string conversationId,
        string? recoverSessionId = null,
        CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));

        if (recoverSessionId != null)
            ValidateRecoveryState(await GetSessionAsync(recoverSessionId, deadline.Token).ConfigureAwait(false), recoverSessionId, conversationId);

        var initial = await ConnectPhysicalAsync(model, conversationId, recoverSessionId, deadline.Token);

        return new RecoveringLiveVoiceSession(initial, (id, token) => ConnectPhysicalAsync(model, conversationId, id, token), async (id, token) => ValidateRecoveryState(await GetSessionAsync(id, token).ConfigureAwait(false), id, conversationId), recoverSessionId, websocketFallbackEnabled: model.AppTransports?.WebsocketFallbackEnabled == true && model.AppTransports.Supported.Contains("websocket"), diagnostic: (phase, error) => _logger?.Warn($"Live recovery: phase={phase}; exception={error.GetType().Name}; hresult={error.HResult}; socketError={(error as WebSocketException)?.WebSocketErrorCode}; sendReason={(error as VoiceSendException)?.Reason}; queuedBytes={(error as VoiceSendException)?.QueuedBytes}; ageMs={(error as VoiceSendException)?.AgeMilliseconds:F1}"));
    }

    internal static void ValidateRecoveryState(JsonElement response, string sessionId, string conversationId)
    {
        if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("session", out var saved) || saved.ValueKind != JsonValueKind.Object || !saved.TryGetProperty("sessionId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != sessionId || !saved.TryGetProperty("conversationId", out var conversation) || conversation.ValueKind != JsonValueKind.String || conversation.GetString() != conversationId || !saved.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(status.GetString()))
            throw new InvalidDataException("Saved voice state does not belong to this call.");

        if (status.GetString() == "closed")
            throw new VoiceSessionClosedException();
    }

    private async Task<ILiveVoiceSession> ConnectPhysicalAsync(
        VoiceModelDto model,
        string conversationId,
        string? recoverSessionId,
        CancellationToken cancellationToken)
    {
        if (!model.IsLive || !model.Availability.Configured || string.IsNullOrWhiteSpace(conversationId))
            throw new InvalidOperationException("A compatible model and conversation are required.");

        var api = new Uri(_endpoint.ApiBaseUrl);
        var uri = new UriBuilder(api)
        {
            Scheme = api.Scheme == "https" ? "wss" : "ws",
            Path = model.WebsocketRoute,
            Port = api.IsDefaultPort ? -1 : api.Port,
            Query = "authRenewal=1"
        }.Uri;
        var socket = new ClientWebSocket();
        var generation = _renewal.Generation;
        var accessToken = _tokens.GetAccessToken();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {accessToken}");

        try
        {
            await socket.ConnectAsync(uri, cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        return new LiveVoiceSession(socket, model.Id, conversationId, recoverSessionId, renewal: _renewal, upgradedToken: accessToken, authorizationGeneration: generation);
    }
}
