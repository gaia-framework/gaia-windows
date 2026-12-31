using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gaia.Sdk.Core;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Contracts.Models.Notifications;

namespace Gaia.Sdk.Media;

public sealed partial class MediaCreationClient : GaiaApiClient
{
    private readonly HttpClient _http;
    private readonly IGaiaTokenProvider _tokens;

    public MediaCreationClient(HttpClient http, IGaiaEndpointProvider endpoint, IGaiaTokenProvider tokens,
        IGaiaAuthRefreshHandler refresh) : base(http, endpoint, tokens, refresh)
    {
        _http = http;
        _tokens = tokens;
    }

    private sealed record Catalog(List<VideoModel> Models);
    private sealed record LayerDocument(string Svg);

    public async Task<IReadOnlyList<VideoModel>> ListVideoModelsAsync(CancellationToken cancellation = default) =>
        (await GetJsonAsync<Catalog>("/models?type=video", cancellation)).Models;

    public Task<VideoGenerationResponse> GenerateVideoAsync(VideoGenerationRequest request, CancellationToken cancellation = default) =>
        SubmitOnceAsync<VideoGenerationResponse>("/videos", request, cancellation);

    public Task<string> CreateLayerDocumentAsync(string sourceMediaId, CancellationToken cancellation = default) =>
        PrepareLayerDocumentAsync(new LayerDocumentRequest(sourceMediaId), cancellation);

    /// <summary>Prepares layers once, or opens a document previously prepared by a chat tool.</summary>
    public async Task<string> PrepareLayerDocumentAsync(LayerDocumentRequest request, CancellationToken cancellation = default) =>
        (await SubmitOnceAsync<LayerDocument>("/images/layer-documents", request, cancellation)).Svg;

    private async Task<TResult> SubmitOnceAsync<TResult>(string path, object request, CancellationToken cancellation)
    {
        // A provider can return its own 401 after submission. Never replay a billable operation.
        using var message = CreateJsonRequest(HttpMethod.Post, path, request, _tokens.GetAccessToken());
        using var response = await _http.SendAsync(message, cancellation);
        await EnsureSuccessAsync(response, cancellation);
        return JsonSerializer.Deserialize<TResult>(await response.Content.ReadAsStringAsync(cancellation), GaiaJson.Options)
            ?? throw new InvalidDataException("The server returned an empty generation response.");
    }

    /// <summary>Opens an authenticated original image response. The caller owns the response and its stream.</summary>
    public Task<HttpResponseMessage> DownloadImageAsync(string mediaId, CancellationToken cancellation = default) =>
        SendDownloadAsync(token => CreateJsonRequest(HttpMethod.Get, $"/media/{Uri.EscapeDataString(mediaId)}/download", null, token), cancellation);

    public async Task<MediaDto> UploadImageAsync(byte[] image, string mime, string name, CancellationToken cancellation = default)
    {
        if (image.Length is 0 or > 20 * 1024 * 1024 || mime is not ("image/png" or "image/jpeg" or "image/webp"))
            throw new ArgumentException("Choose a PNG, JPEG, or WebP image up to 20 MB.");

        using var response = await SendAsync(token =>
        {
            var request = CreateJsonRequest(HttpMethod.Post, "/media/images", null, token);
            var part = new ByteArrayContent(image);
            part.Headers.ContentType = new MediaTypeHeaderValue(mime);
            var form = new MultipartFormDataContent();
            form.Add(part, "image", Path.GetFileName(name));
            request.Content = form;
            return request;
        }, cancellation);

        return JsonSerializer.Deserialize<MediaDto>(await response.Content.ReadAsStringAsync(cancellation), JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("The server returned no saved image.");
    }

    /// <summary>Streams one MP4 into GAIA. The caller owns the seekable stream and must keep it open until completion.</summary>
    public async Task<MediaDto> UploadVideoAsync(Stream video, string name, long maximumBytes, CancellationToken cancellation = default)
    {
        if (!video.CanRead || !video.CanSeek || video.Length <= 0 || video.Length > maximumBytes)
            throw new ArgumentException("Choose a nonempty MP4 within the model's upload limit.", nameof(video));

        var fileName = Path.GetFileName(name);
        if (!string.Equals(Path.GetExtension(fileName), ".mp4", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose an MP4 video.", nameof(name));

        using var response = await SendAsync(token =>
        {
            // The SDK can renew authentication once before a successful upload.
            video.Position = 0;
            var request = CreateJsonRequest(HttpMethod.Post, "/media/videos", null, token);
            var part = new StreamContent(video);
            part.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
            var form = new MultipartFormDataContent();
            form.Add(part, "video", fileName);
            request.Content = form;
            return request;
        }, cancellation);

        var media = JsonSerializer.Deserialize<MediaDto>(await response.Content.ReadAsStringAsync(cancellation), JsonSerializerOptions.Web);
        if (string.IsNullOrWhiteSpace(media?.Id) || !media.IsVideo)
            throw new InvalidDataException("The server did not return a saved video.");

        return media;
    }

    public Task CreateVideoNotificationAsync(string title, string detail, string? mediaId, CancellationToken cancellation = default) =>
        SendForSuccessAsync(HttpMethod.Post, "/notifications", VideoNotification(title, detail, mediaId), cancellation);

    /// <summary>Returns the saved notification for matching a live event, or null for an empty success response.</summary>
    public async Task<NotificationItem?> CreateVideoNotificationWithResultAsync(string title, string detail, string? mediaId,
        CancellationToken cancellation = default)
    {
        var json = await SendScopedAsync(HttpMethod.Post, "/notifications", VideoNotification(title, detail, mediaId), cancellation);
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<NotificationItem>(json, GaiaJson.Options);
    }

    private static object VideoNotification(string title, string detail, string? mediaId)
    {
        string href = mediaId == null ? "/library" : $"/library?video={Uri.EscapeDataString(mediaId)}";
        return new
        {
            type = mediaId == null ? "media.video_failed" : "media.video_saved",
            title, preview = detail[..Math.Min(160, detail.Length)],
            sourceType = mediaId == null ? null : "media", sourceId = mediaId,
            action = new { type = "open_url", label = mediaId == null ? "Open library" : "View video", href }
        };
    }
}

public sealed record VideoModel(string Id, string Provider, string? DisplayName, VideoCapabilities? Capabilities)
{
    public override string ToString() => DisplayName ?? Id;
}

public sealed record VideoCapabilities(bool TextToVideo, bool ImageToVideo, bool ReferenceImages, bool FirstLastFrames,
    string[] AspectRatios, string[] Resolutions, int MaxReferences, bool VideoEditing, bool VideoExtension,
    bool DurationControl, Dictionary<string, VideoDuration>? DurationSeconds, int? MaxDuration, bool OutputAudio,
    bool StartFrameOnly, bool AutomaticDuration, string[]? RenderModes, bool EditPreservesDuration,
    bool ExtensionVideoOnly, VideoReferenceLimits? ReferenceLimits);

public sealed record VideoDuration(int Min, int Max, int Default, int[]? AllowedValues);
public sealed record VideoReferenceLimits(int MaxImages, int MaxVideos, int MaxAudio, int MaxClipSeconds,
    bool ClipLimitPerReference, bool StandaloneLastFrame);
public sealed record VideoReference(string MediaId, string Role);

public sealed record VideoGenerationRequest(string Model, string Prompt)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Operation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Duration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Audio { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RenderMode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? AspectRatio { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Resolution { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<VideoReference>? References { get; init; }
}

public sealed record VideoGenerationResponse(List<MediaDto> Media, List<string> Videos);
