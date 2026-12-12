using System.Net;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Core;
using Gaia.Sdk.Media;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.ViewModels.Media;

namespace GaiaDesktop.Tests;

public sealed class MediaCreationTests
{
    private static readonly VideoCapabilities FrameCaps = new(true, true, false, true, ["16:9"], ["720p"], 2, true, true,
        true, new() { ["imageToVideo"] = new(3, 8, 5, [3, 5, 8]) }, 8, false, false, false, null, true, true,
        new(2, 1, 0, 15, false, false));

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
        using var renders = new VideoRenderService(client, new Toast(), events);
        using var cancel = new CancellationTokenSource();
        var operation = renders.RenderAsync(new("fixture", "prompt"), cancel);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, renders.Pending);
        events.PublishLogoutRequested(new());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(0, renders.Pending);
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
        using var renders = new VideoRenderService(new MediaCreationClient(http, authority, authority, authority), new Toast(), new EventAggregator());
        using var cancel = new CancellationTokenSource();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => renders.RenderAsync(new("fixture", "prompt"), cancel));
        Assert.Contains("uncertain", error.Message, StringComparison.Ordinal);
        Assert.Equal(["/videos", "/notifications"], requests);
    }

    private sealed class Authority : IGaiaEndpointProvider, IGaiaTokenProvider, IGaiaAuthRefreshHandler
    {
        public int Refreshes { get; private set; }
        public string ApiBaseUrl => "https://gaia.test";
        public string GetAccessToken() => "fixture";
        public Task<string?> RefreshTokenAsync(CancellationToken cancellationToken = default)
        {
            Refreshes++;
            return Task.FromResult<string?>("refreshed");
        }
    }

    private sealed class Toast : IInAppNotificationService
    {
        public void Display(string message, int duration = 3000) { }
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private static HttpResponseMessage Response(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json) };
}
