using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Core;
using Gaia.Sdk.Media;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.ViewModels.Media;

namespace GaiaDesktop.Tests;

public sealed partial class MediaCreationTests
{
    private static readonly VideoCapabilities FrameCaps = new(true, true, false, true, ["16:9"], ["720p"], 2, true, true,
        true, new() { ["imageToVideo"] = new(3, 8, 5, [3, 5, 8]) }, 8, false, false, false, null, true, true,
        new(2, 1, 0, 15, false, false));

    [Theory]
    [InlineData("generate_image", "images", "image")]
    [InlineData("generate_video", "videos", "video")]
    [InlineData("generate_music", "audio", "audio")]
    public void InvalidMediaCannotDisplaceValidDuplicatesOrCountTowardTheDisplayLimit(string function, string field, string kind)
    {
        var result = JsonSerializer.SerializeToElement(new Dictionary<string, object[]>
        {
            [field] =
            [
                new { mediaId = "first", mimeType = "text/plain" },
                new { mediaId = "first", type = "other" },
                new { mediaId = "first", type = kind, mimeType = kind + "/test", fileSize = 12 },
                new { mediaId = "first" },
                new { mediaId = "two" },
                new { mediaId = "three" },
                new { mediaId = "four" },
                new { mediaId = "five" },
            ],
        });

        foreach (var payload in new[] { result, JsonSerializer.SerializeToElement(new { value = result }) })
        {
            var tool = new MessageContentItem { Type = "tool_invocation", FunctionName = function, Status = "completed", DisplayResult = payload };
            var items = tool.ToolImages.Concat(tool.ToolVideos).Concat(tool.ToolMusic).ToArray();
            Assert.Equal(["first", "two", "three", "four"], items.Select(item => item.MediaId));
            Assert.Equal(12, items[0].FileSize);
            Assert.All(items, item => Assert.Equal(kind, item.Type));
        }
    }

    [Fact]
    public void FrameReferencesKeepOrderAndRejectDuplicateRoles()
    {
        var composer = new VideoComposer { Mode = "frames", Model = new("fixture", "provider", "Frame model", FrameCaps) };
        var image = new MediaDto { Id = "saved", Type = "image" };
        composer.References.Add(new(image, "firstFrame"));
        Assert.True(composer.Accepts(image));
        composer.References.Add(new(image, "firstFrame"));
        Assert.Throws<InvalidOperationException>(() => composer.Build("motion", "16:9", "720p", "fast", 5, true));
        composer.References[1] = new(image, "lastFrame");

        var request = composer.Build("motion", "16:9", "720p", "fast", 5, true);
        Assert.Equal(["firstFrame", "lastFrame"], request.References!.Select(item => item.Role));
        Assert.Equal("adaptive", request.AspectRatio);
        Assert.Null(request.Audio);
        Assert.Null(request.RenderMode);
        Assert.False(composer.Accepts(image));
        Assert.Throws<InvalidOperationException>(() => composer.Build("motion", null, null, null, 4, false));
    }

    [Fact]
    public void SingleFrameAndVideoOnlyExtensionFollowCatalog()
    {
        var composer = new VideoComposer { Model = new("fixture", "provider", "Start frame", FrameCaps with { FirstLastFrames = false, MaxReferences = 1, StartFrameOnly = true }), Mode = "frames" };
        var image = new MediaDto { Id = "image", Type = "image" };
        composer.References.Add(new(image, "lastFrame"));
        Assert.Throws<InvalidOperationException>(() => composer.Build("animate", null, null, null, 5, true));
        composer.Mode = "extend";
        composer.References.Clear();
        Assert.False(composer.Accepts(image));
        var clip = new MediaDto { Id = "clip", Type = "video" };
        Assert.True(composer.Accepts(clip));
        composer.References.Add(new(clip, "reference"));
        Assert.Equal("extend", composer.Build("extend", null, null, null, 5, true).Operation);
    }

    [Fact]
    public void StandaloneLastFrameRequiresExplicitModelSupport()
    {
        var composer = new VideoComposer { Mode = "frames" };
        Assert.NotNull(composer.SelectionError());
        composer.References.Add(new(new() { Id = "saved", Type = "image" }, "lastFrame"));
        Assert.NotNull(composer.SelectionError());

        composer.Model = new("fixture", "provider", "Frames", FrameCaps with { ReferenceLimits = null });
        Assert.Equal("Choose a start frame.", composer.SelectionError());
        composer.Model = composer.Model with
        {
            Capabilities = FrameCaps with { ReferenceLimits = FrameCaps.ReferenceLimits! with { StandaloneLastFrame = true } }
        };
        Assert.Null(composer.SelectionError());
        Assert.Equal("adaptive", composer.Build("motion", null, null, null, 5, false).AspectRatio);
    }

    [Fact]
    public void RetainedReferencesAreValidatedAgainstNewModelAndMode()
    {
        var media = new MediaDto { Id = "saved", Type = "image" };
        var composer = new VideoComposer { Model = new("fixture", "provider", "Frames", FrameCaps), Mode = "frames" };
        composer.References.Add(new(media, "firstFrame"));
        Assert.Null(composer.SelectionError());
        composer.Mode = "reference";
        Assert.NotNull(composer.SelectionError());
        composer.Model = composer.Model with { Capabilities = FrameCaps with { ReferenceImages = true } };
        Assert.NotNull(composer.SelectionError());
        composer.References[0] = new(media, "reference");
        Assert.Null(composer.SelectionError());
        composer.References.Add(new(media, "reference"));
        Assert.NotNull(composer.SelectionError());
    }

    [Theory]
    [InlineData(false, 7.5, 7.5, false)]
    [InlineData(false, 7.5, 8, true)]
    [InlineData(true, 12, 12, false)]
    [InlineData(true, 12, 16, true)]
    public void ClipDurationLimitsFollowTheCatalog(bool perClip, double first, double second, bool exceedsLimit)
    {
        var capabilities = FrameCaps with
        {
            TextToVideo = false,
            ReferenceImages = true,
            MaxReferences = 4,
            ReferenceLimits = new(0, 2, 2, 15, perClip, false),
        };
        var composer = new VideoComposer { Model = new("fixture", "provider", "References", capabilities) };
        Assert.NotNull(composer.SelectionError());
        composer.References.Add(new(new() { Id = "video1", Type = "video", Duration = first }, "reference"));
        composer.References.Add(new(new() { Id = "video2", Type = "video", Duration = second }, "reference"));
        composer.References.Add(new(new() { Id = "audio", Type = "audio", Duration = 12 }, "reference"));
        Assert.Equal(exceedsLimit, composer.SelectionError() != null);
    }

    [Fact]
    public void VideoToolResultsReconcileWithoutReplacingSavedClip()
    {
        var tool = new MessageContentItem { Type = "tool_invocation", FunctionName = "generate_video", Status = "running" };
        Assert.True(tool.IsVideoToolRunning);
        tool.Status = "completed";
        JsonElement Output(string url) => JsonSerializer.SerializeToElement(new { value = new { videos = new[] {
            new { type = "video", mediaId = "saved", mimeType = "video/mp4", url },
            new { type = "image", mediaId = "wrong", mimeType = "image/jpeg", url },
        } } });
        tool.DisplayResult = Output("https://example.test/first");
        var first = Assert.Single(tool.ToolVideos);
        Assert.Empty(tool.ToolImages);
        tool.DisplayResult = Output("https://example.test/fresh");
        Assert.Same(first, Assert.Single(tool.ToolVideos));
        Assert.Equal("https://example.test/fresh", first.Url);
        tool.Status = "failed";
        Assert.Empty(tool.ToolVideos);
    }

    [Fact]
    public async Task UploadUsesRenamedMultipartFileAndImageMime()
    {
        var authority = new Authority();
        using var transport = new Handler(async (request, token) =>
        {
            Assert.Equal("https://gaia.test/media/images", request.RequestUri!.AbsoluteUri);
            Assert.Equal("fixture", request.Headers.Authorization!.Parameter);
            using var part = Assert.Single((MultipartFormDataContent)request.Content!);
            Assert.Equal("image", part.Headers.ContentDisposition!.Name!.Trim('"'));
            Assert.Equal("Poster.png", part.Headers.ContentDisposition.FileName!.Trim('"'));
            Assert.Equal("image/png", part.Headers.ContentType!.MediaType);
            Assert.Equal(new byte[] { 1, 2, 3 }, await part.ReadAsByteArrayAsync(token));
            return Response("""{"id":"saved","type":"image"}""");
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        var saved = await client.UploadImageAsync([1,2,3], "image/png", "Poster.png");
        Assert.Equal("saved", saved.Id);
    }

    [Fact]
    public async Task MultipartVideoRespectsBytesAndRewindsAfterAuthRefresh()
    {
        var authority = new Authority();
        var requests = 0;
        using var transport = new Handler(async (request, token) =>
        {
            Assert.Equal("https://gaia.test/media/videos", request.RequestUri!.AbsoluteUri);
            var part = Assert.Single((MultipartFormDataContent)request.Content!);
            Assert.IsType<StreamContent>(part);
            Assert.Equal("video", part.Headers.ContentDisposition!.Name!.Trim('"'));
            Assert.Equal("Clip.mp4", part.Headers.ContentDisposition.FileName!.Trim('"'));
            Assert.Equal("video/mp4", part.Headers.ContentType!.MediaType);
            Assert.Equal(new byte[] { 1, 2, 3 }, await part.ReadAsByteArrayAsync(token));

            requests++;
            return requests == 1 ? Response("{}", HttpStatusCode.Unauthorized) : Response("""{"id":"saved","type":"video"}""");
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        using var clip = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<ArgumentException>(() => client.UploadVideoAsync(clip, "Clip.mp4", 2));
        Assert.Equal(0, requests);
        var saved = await client.UploadVideoAsync(clip, "Clip.mp4", 3);

        Assert.Equal(2, requests);
        Assert.Equal(1, authority.Refreshes);
        Assert.Equal("saved", saved.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProviderCredentialFailureIsNeverResubmittedAsSessionRefresh(bool layerDocument)
    {
        var authority = new Authority();
        int requests = 0;
        using var transport = new Handler((_, _) =>
        {
            requests++;
            return Task.FromResult(Response("""{"code":"video_provider_rejected","error":"provider credential"}""", HttpStatusCode.Unauthorized));
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        var failure = await Assert.ThrowsAsync<GaiaApiException>(() => layerDocument
            ? (Task)client.CreateLayerDocumentAsync("saved") : client.GenerateVideoAsync(new("fixture", "prompt")));
        Assert.Equal("video_provider_rejected", failure.Code);
        Assert.Equal(1, requests);
        Assert.Equal(0, authority.Refreshes);
    }

    [Fact]
    public async Task LogoutCancelsOutstandingNotificationAfterProviderResult()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var transport = new Handler(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath == "/videos")
                return Response("""{"media":[{"id":"clip","type":"video"}],"videos":[]}""");
            Assert.Equal("/notifications", request.RequestUri.AbsolutePath);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("media.video_saved", body.RootElement.GetProperty("type").GetString());
            Assert.Equal("/library?video=clip", body.RootElement.GetProperty("action").GetProperty("href").GetString());
            waiting.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException();
        });
        var authority = new Authority();
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        var events = new EventAggregator();
        var toast = new Toast();
        using var feed = VideoNotificationHttp(true);
        var notices = VideoNotices(feed, toast, []);
        await notices.RefreshAsync();
        using var renders = new VideoRenderService(client, notices, events);
        using var cancel = new CancellationTokenSource();
        var operation = renders.RenderAsync(new("fixture", "prompt"), cancel);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, renders.Pending);
        events.PublishLogoutRequested(new());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, renders.Pending);
        Assert.Empty(toast.Messages);
    }

    [Fact]
    public async Task UncertainTimeoutSendsAttentionNoticeWithoutRetry()
    {
        var requests = new List<string>();
        using var transport = new Handler(async (request, token) =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            if (request.RequestUri.AbsolutePath == "/videos") throw new TaskCanceledException("timeout");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("media.video_failed", body.RootElement.GetProperty("type").GetString());
            return Response("{}");
        });
        var authority = new Authority();
        using var http = new HttpClient(transport);
        var toast = new Toast();
        using var feed = VideoNotificationHttp(true);
        var notices = VideoNotices(feed, toast, []);
        await notices.RefreshAsync();
        using var renders = new VideoRenderService(new MediaCreationClient(http, authority, authority, authority), notices, new EventAggregator());
        using var cancel = new CancellationTokenSource();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => renders.RenderAsync(new("fixture", "prompt"), cancel));
        Assert.Contains("uncertain", error.Message, StringComparison.Ordinal);
        Assert.Equal(["/videos", "/notifications"], requests);
        Assert.Empty(toast.Messages);
    }

    [Fact]
    public async Task ResumeChecksTheManifestAndSendsOnlyMissingPartsAfterALostResponse()
    {
        var authority = new Authority();
        var begins = 0;
        var sent = new List<int>();
        var bytes = new byte[] { 1, 2, 3, 4, 5, 6, 7 };
        var hashes = bytes.Chunk(3).Select(part => Convert.ToHexStringLower(SHA256.HashData(part))).ToList();
        var progress = new UploadProgressLog();
        using var transport = new Handler(async (request, token) =>
        {
            Assert.Equal("fixture", request.Headers.Authorization?.Parameter);
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/media/uploads")
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
                var body = json.RootElement;
                Assert.Equal("Recording.wav", body.GetProperty("fileName").GetString());
                Assert.Equal("audio/wav", body.GetProperty("mimeType").GetString());
                Assert.Equal(bytes.Length, body.GetProperty("size").GetInt32());
                Assert.Equal(hashes, body.GetProperty("partHashes").Deserialize<List<string>>());
                begins++;
                return Response(begins == 1
                    ? """{"uploadId":"session","missingParts":[1,2]}"""
                    : """{"uploadId":"session","missingParts":[2]}""");
            }

            if (path.EndsWith("/complete", StringComparison.Ordinal))
            {
                Assert.Equal("/media/uploads/session/complete", path);
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Equal("{}", await request.Content!.ReadAsStringAsync(token));
                return Response("""{"id":"audio-id","type":"audio"}""");
            }

            Assert.Equal(HttpMethod.Put, request.Method);
            var index = int.Parse(path.Split('/').Last(), System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal($"/media/uploads/session/parts/{index}", path);
            sent.Add(index);
            Assert.Equal("application/octet-stream", request.Content!.Headers.ContentType?.MediaType);
            Assert.Equal(bytes.Chunk(3).ElementAt(index), await request.Content.ReadAsByteArrayAsync(token));
            if (index == 1) throw new HttpRequestException("Response dropped after confirming part 1.");
            return Response("", HttpStatusCode.NoContent);
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        using var input = new MemoryStream(bytes);
        var saved = await client.UploadClipAsync(input, "Recording.wav", "audio/wav", 7, 3, progress);

        Assert.Equal("audio-id", saved.Id);
        Assert.Equal(2, begins);
        Assert.Equal([1, 2], sent);
        Assert.Equal(MediaUploadStage.Hashing, progress.Events.First().Stage);
        Assert.Equal(MediaUploadStage.Finalizing, progress.Events.Last().Stage);
        Assert.Equal([3L, 6L, 7L], progress.Events.Where(evt => evt.Stage == MediaUploadStage.Uploading)
            .Select(evt => evt.ProcessedBytes));
    }

    [Fact]
    public async Task CancelAndReselectUsesTheSameManifestWithoutReplayingSavedChunks()
    {
        var authority = new Authority();
        var manifests = new List<string>();
        using var stop = new CancellationTokenSource();
        using var transport = new Handler(async (request, token) =>
        {
            if (request.Method == HttpMethod.Put)
            {
                Assert.Single(manifests);
                stop.Cancel();
                return Response("", HttpStatusCode.NoContent);
            }

            if (request.RequestUri!.AbsolutePath.EndsWith("/complete", StringComparison.Ordinal))
                return Response("""{"id":"completed","type":"video"}""");

            manifests.Add(await request.Content!.ReadAsStringAsync(token));
            return Response(manifests.Count == 1
                ? """{"uploadId":"abc-123","missingParts":[0]}"""
                : """{"uploadId":"abc-123","missingParts":[]}""");
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        using var video = new MemoryStream([0, 1]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.UploadClipAsync(video, "scene.mp4", "video/mp4", 2, 2, cancellation: stop.Token));
        Assert.Single(manifests);

        using var reselected = new MemoryStream([0, 1]);
        var fresh = new MediaCreationClient(http, authority, authority, authority);
        var saved = await fresh.UploadClipAsync(reselected, "scene.mp4", "video/mp4", 2, 2);
        Assert.Equal("completed", saved.Id);
        Assert.Equal(2, manifests.Count);
        Assert.Equal(manifests[0], manifests[1]);
    }

    [Theory]
    [InlineData("""{"uploadId":"session","missingParts":[-1]}""")]
    [InlineData("""{"uploadId":"session","missingParts":[2]}""")]
    [InlineData("""{"uploadId":"session","missingParts":[0,0]}""")]
    [InlineData("""{"uploadId":"../other","missingParts":[]}""")]
    [InlineData("""{"uploadId":"session"}""")]
    public async Task BadManifestsNeverTriggerPartWrites(string invalid)
    {
        var requests = 0;
        var authority = new Authority();
        using var transport = new Handler((_, _) =>
        {
            requests++;
            return Task.FromResult(Response(invalid));
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        using var source = new MemoryStream([0, 1]);
        await Assert.ThrowsAsync<ArgumentException>(() => client.UploadClipAsync(source, "a.mp4", "video/mp4", 1, 1));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.UploadClipAsync(source, "a.mp4", "video/mp4", 2, int.MaxValue));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.UploadClipAsync(source, "a.mp4", "video/mp4", 2, 1));
        Assert.Equal(1, requests);
    }

    [Theory]
    [InlineData("""{"id":"", "type":"audio"}""")]
    [InlineData("""{"id":"saved", "type":"video"}""")]
    [InlineData("""{"id":"saved"}""")]
    public async Task CompletionRequiresASavedIdAndMatchingType(string result)
    {
        var authority = new Authority();
        using var transport = new Handler((request, _) => Task.FromResult(Response(
            request.RequestUri!.AbsolutePath.EndsWith("/complete", StringComparison.Ordinal)
                ? result
                : """{"uploadId":"session","missingParts":[]}""")));
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        using var input = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<InvalidDataException>(() => client.UploadClipAsync(input, "clip.wav", "audio/wav", 3, 3));
    }

    private sealed class UploadProgressLog : IProgress<MediaUploadProgress>
    {
        public List<MediaUploadProgress> Events { get; } = [];

        public void Report(MediaUploadProgress value) => Events.Add(value);
    }

    private sealed class Authority : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public int Refreshes { get; private set; }

        public string? RefreshResult { get; init; } = "refreshed";

        public string ApiBaseUrl { get; set; } = "https://gaia.test";
        public string GetAccessToken() => "fixture";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
        {
            Refreshes++;
            return Task.FromResult(RefreshResult);
        }
    }

    private sealed class Toast : IInAppNotificationService
    {
        public List<string> Messages { get; } = [];

        public void Display(string message, int duration = 3000) => Messages.Add(message);
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private static HttpResponseMessage Response(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json) };
}
