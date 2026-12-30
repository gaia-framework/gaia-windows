using System.Net;
using System.Reflection;
using System.Text.Json;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Contracts.Dto.Media;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Contracts.Services.Common;
using Gaia.Sdk.Core;
using Gaia.Sdk.Notifications;
using Gaia.Sdk.Media;
using GaiaDesktop.Services.Events;
using GaiaDesktop.Services.Notifications;
using GaiaDesktop.Shared.Models.Notifications;
using GaiaDesktop.Shared.Services.Authentication;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Notifications;
using Stub = GaiaDesktop.Tests.ChatImageDraftSettingsTests.InterfaceStub;
using GaiaDesktop.Shared.ViewModels.Media;
using GaiaDesktop.Shared.ViewModels.Pages;

namespace GaiaDesktop.Tests;

public sealed partial class MediaCreationTests
{
    private static readonly MusicModel TrackModel = new("provider/music", "provider", "Music",
        new MusicCapabilities(["mp3", "wav"], true, true, 3, 307, 67108864, 8388608));

    private const string Track = """
        {"id":"track","type":"audio","mimeType":"audio/mpeg","status":"ready","generationModel":"provider/music",
         "metadata":{"music":true,"editable":true,"songText":"Original chorus","songTitle":"  Drift  "}}
        """;

    [Fact]
    public async Task DiscoverModelsAndSubmitLibraryDeliveryOnceWithoutProviderState()
    {
        var authority = new Authority();
        var calls = new List<string>();
        using var transport = new Handler(async (request, token) =>
        {
            calls.Add(request.RequestUri!.PathAndQuery);
            Assert.Equal("fixture", request.Headers.Authorization!.Parameter);

            if (request.Method == HttpMethod.Get)
                return Response("""
                    {"defaultModel":"provider/music","models":[{"id":"provider/music","provider":"provider","providerModel":"music","displayName":"Music",
                    "type":"music","capabilities":{"formats":["mp3","wav"],"audioReference":true,"editing":true,
                    "minReferenceSeconds":3,"maxReferenceSeconds":307,"maxReferenceBytes":67108864,"uploadPartBytes":8388608}}]}
                    """);

            Assert.Equal(HttpMethod.Post, request.Method);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var fields = body.RootElement;
            Assert.Equal(4, fields.EnumerateObject().Count());
            Assert.Equal("provider/music", fields.GetProperty("model").GetString());
            Assert.Equal("edit", fields.GetProperty("prompt").GetString());
            Assert.Equal("wav", fields.GetProperty("format").GetString());
            Assert.Equal("old", fields.GetProperty("editMediaId").GetString());

            return Response($$"""{"media":[{{Track}}],"completionNotified":true}""");
        });

        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        var model = Assert.Single(await client.ListMusicModelsAsync());
        Assert.Equal(TrackModel.Capabilities.Formats, model.Capabilities.Formats);
        Assert.Equal(8388608, model.Capabilities.UploadPartBytes);
        Assert.Equal(67108864, model.Capabilities.MaxReferenceBytes);

        using var renders = new MusicRenderService(client, new EventAggregator(), new Toast());
        var states = new List<bool>();
        renders.Changed += (_, change) => states.Add(change.Finished);
        var result = await renders.RenderAsync(new MusicGenerationRequest(model.Id, "edit", "wav") { EditMediaId = "old" });

        Assert.Equal([false, true], states);
        Assert.True(result.IsMusic);
        Assert.True(result.IsEditableMusic);
        Assert.Equal("Original chorus", result.SongText);
        Assert.Equal("Drift", result.SongTitle);
        Assert.Equal(0, renders.Pending);
        Assert.Equal(["/music/models", "/music?delivery=library"], calls);
    }

    [Fact]
    public async Task MusicDiscoveryUsesAuthenticatedCatalogWithConfiguredDefaultFirst()
    {
        var authority = new Authority();
        using var transport = new Handler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/music/models", request.RequestUri!.PathAndQuery);
            Assert.Equal("fixture", request.Headers.Authorization!.Parameter);

            return Task.FromResult(Response("""
                {"defaultModel":"provider/b","models":[
                    {"id":"provider/a","provider":"provider","type":"music","capabilities":{"formats":["wav"]}},
                    {"id":"provider/b","provider":"provider","type":"music","capabilities":{"formats":["mp3"]}}
                ]}
                """));
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);

        var models = await client.ListMusicModelsAsync();

        Assert.Equal(["provider/b", "provider/a"], models.Select(model => model.Id));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task MusicDiscoveryOnlyTreatsMissingRouteAsUnsupported(HttpStatusCode status)
    {
        var calls = new List<string>();
        var authority = new Authority();
        using var transport = new Handler((request, _) =>
        {
            calls.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(Response("{}", status));
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);

        if (status == HttpStatusCode.NotFound)
            Assert.Empty(await client.ListMusicModelsAsync());
        else
            Assert.Equal(status, (await Assert.ThrowsAsync<GaiaApiException>(() => client.ListMusicModelsAsync())).StatusCode);

        Assert.Equal(["/music/models"], calls);
    }

    [Theory]
    [InlineData("""{"models":[]}""")]
    [InlineData("""{"models":null}""")]
    [InlineData("""{"models":[{"type":"music","id":"provider/model","capabilities":{"formats":[null]}}]}""")]
    [InlineData("""{"models":[{"type":"chat","id":"another/model","capabilities":{"formats":["wav"]}}]}""")]
    [InlineData("""{"models":[{"type":"music","id":"provider/model","capabilities":{"formats":[]}}]}""")]
    public async Task EmptyOrUnfilteredCatalogDoesNotOfferMusic(string catalog)
    {
        var authority = new Authority();
        using var transport = new Handler((_, _) => Task.FromResult(Response(catalog)));
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);

        Assert.Empty(await client.ListMusicModelsAsync());
    }

    [Fact]
    public void MusicFieldsAreIgnoredOnUnrelatedMediaAndMalformedMetadata()
    {
        var item = JsonSerializer.Deserialize<MediaDto>(Track)!;
        item.Type = "video";
        Assert.Null(item.SongTitle);
        Assert.Null(item.SongText);
        Assert.False(item.IsEditableMusic);

        item.Type = "audio";
        item.Metadata!["music"] = "true";
        Assert.Null(item.SongTitle);
        Assert.Null(item.SongText);
        Assert.False(item.IsEditableMusic);

        item.Metadata["music"] = true;
        item.Metadata["songTitle"] = 1;
        Assert.Null(item.SongTitle);
        item.Metadata["songTitle"] = "Blue";
        Assert.Equal("Blue", item.SongTitle);
    }

    [Fact]
    public void EditingValidatesModelAndSwitchingModesClearsOldMedia()
    {
        var track = JsonSerializer.Deserialize<MediaDto>(Track)!;
        var composer = new MusicComposer(TrackModel) { Prompt = "  test  ", Task = MusicTask.Edit, Source = track };

        var edit = composer.Build();
        Assert.Equal("track", edit.EditMediaId);
        Assert.Null(edit.ReferenceMediaId);
        Assert.Equal("test", edit.Prompt);

        track.GenerationModel = "another/music";
        Assert.False(composer.CanGenerate);
        track.GenerationModel = TrackModel.Id;
        track.Metadata!["editable"] = false;
        Assert.False(composer.CanGenerate);

        composer.Task = MusicTask.Reference;
        Assert.Null(composer.Source);
        Assert.False(composer.CanGenerate);
        composer.Source = new MediaDto { Id = "ref", Type = "audio", MimeType = "audio/wav", Duration = 3 };
        var reference = composer.Build();
        Assert.Equal("ref", reference.ReferenceMediaId);
        Assert.Null(reference.EditMediaId);

        composer.Model = TrackModel with { Capabilities = TrackModel.Capabilities with { AudioReference = false, Editing = false } };
        Assert.Single(composer.Choices);
        Assert.Null(composer.Source);
        Assert.Equal(MusicTask.Create, composer.Task);
        Assert.True(composer.CanGenerate);

        composer.Task = MusicTask.Reference;
        Assert.False(composer.CanUpload);
        Assert.False(composer.Accepts(track));
        Assert.Throws<InvalidOperationException>(composer.Build);
    }

    [Theory]
    [InlineData("audio/wav", 2.5, 200, false)]
    [InlineData("audio/wav", 3, 67108864, true)]
    [InlineData("audio/mpeg", 307, 200, true)]
    [InlineData("audio/mpeg", 308, 200, false)]
    [InlineData("audio/mpeg", 25, 67108865, false)]
    [InlineData("audio/ogg", 25, 200, false)]
    public void InstrumentalLimitsMatchCatalog(string mime, double duration, long size, bool accepted)
    {
        var composer = new MusicComposer(TrackModel) { Task = MusicTask.Reference };
        var file = new MediaDto { Id = "clip", Type = "audio", MimeType = mime, FileSize = size, Duration = duration };
        Assert.Equal(accepted, composer.Accepts(file));
        file.Status = "deletion_pending";
        Assert.False(composer.Accepts(file));
    }

    [Fact]
    public async Task ConflictingInputsFailLocallyAndBillingErrorsAreNeverRetried()
    {
        var authority = new Authority();
        var calls = 0;
        using var transport = new Handler((_, _) =>
        {
            calls++;
            return Task.FromResult(Response("""{"code":"music_provider_rejected","error":"rejected"}""", HttpStatusCode.Unauthorized));
        });
        using var http = new HttpClient(transport);
        var client = new MediaCreationClient(http, authority, authority, authority);
        var request = new MusicGenerationRequest(TrackModel.Id, "song", "mp3");
        await Assert.ThrowsAsync<ArgumentException>(() => client.GenerateMusicAsync(request with { EditMediaId = "old", ReferenceMediaId = "ref" }));
        Assert.Equal(0, calls);

        await Assert.ThrowsAsync<GaiaApiException>(() => client.GenerateMusicAsync(request));
        Assert.Equal(1, calls);
        Assert.Equal(0, authority.Refreshes);
    }

    [Theory]
    [InlineData(401, "music_provider_rejected", false, "provider")]
    [InlineData(401, "", false, "Sign in")]
    [InlineData(502, "", false, "Check your library")]
    [InlineData(503, "", true, "Check your library")]
    [InlineData(429, "", false, "Wait")]
    public async Task BackgroundFailuresDoNotTriggerBlindRetries(int status, string code, bool uncertain, string hint)
    {
        var authority = new Authority();
        var calls = 0;
        using var transport = new Handler((_, _) =>
        {
            calls++;
            return Task.FromResult(Response(JsonSerializer.Serialize(new { code, uncertain }), (HttpStatusCode)status));
        });
        using var http = new HttpClient(transport);
        using var renders = new MusicRenderService(new MediaCreationClient(http, authority, authority, authority), new EventAggregator(), new Toast());
        var request = new MusicGenerationRequest(TrackModel.Id, "song", "mp3");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => renders.RenderAsync(request));
        Assert.Contains(hint, error.Message);
        Assert.Equal(1, calls);
        Assert.Equal(0, renders.Pending);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LostResponseOnlyWarnsAfterTheComposerCloses(bool background)
    {
        var authority = new Authority();
        var sends = 0;
        var closed = false;
        using var transport = new Handler((_, _) =>
        {
            sends++;
            closed = background;
            throw new HttpRequestException("Disconnected");
        });
        using var http = new HttpClient(transport);
        var toast = new Toast();
        using var renders = new MusicRenderService(new MediaCreationClient(http, authority, authority, authority), new EventAggregator(), toast);

        var request = new MusicGenerationRequest(TrackModel.Id, "song", "mp3");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => renders.RenderAsync(request, () => closed));

        Assert.Contains("Check your library", error.Message);
        Assert.Equal(1, sends);
        Assert.Equal(0, renders.Pending);
        if (background)
            Assert.Equal(error.Message, Assert.Single(toast.Messages));
        else
            Assert.Empty(toast.Messages);
    }

    [Fact]
    public async Task LogoutStopsWaitingWithoutSubmittingAnotherGeneration()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var authority = new Authority();
        var calls = 0;
        using var transport = new Handler(async (_, token) =>
        {
            calls++;
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException();
        });
        using var http = new HttpClient(transport);
        var events = new EventAggregator();
        var toast = new Toast();
        using var renders = new MusicRenderService(new MediaCreationClient(http, authority, authority, authority), events, toast);
        var waiting = renders.RenderAsync(new MusicGenerationRequest(TrackModel.Id, "song", "mp3"), () => true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, renders.Pending);

        events.PublishLogoutRequested(new());

        await Assert.ThrowsAsync<InvalidOperationException>(() => waiting);
        Assert.Empty(toast.Messages);
        Assert.Equal(1, calls);
        Assert.Equal(0, renders.Pending);
    }

    [Fact]
    public void MusicToolShowsOnlyCompletedCanonicalAudioAndPreservesPlaybackIdentity()
    {
        var tool = new MessageContentItem { Type = "tool_invocation", FunctionName = "generate_music", Status = "running" };
        Assert.True(tool.IsMusicToolRunning);
        tool.DisplayResult = JsonSerializer.SerializeToElement(new
        {
            audio = new[]
            {
                new { type = "audio", mediaId = "ok" },
                new { type = "audio", mediaId = "ok" },
                new { type = "image", mediaId = "invalid" },
            }
        });
        Assert.False(tool.HasToolMusic);
        tool.Status = "completed";
        var track = Assert.Single(tool.ToolMusic);
        Assert.Equal("audio", track.Type);
        Assert.Equal("ok", track.MediaId);
        Assert.False(tool.HasToolVideos);
        Assert.False(tool.HasToolImages);
        tool.DisplayResult = JsonSerializer.SerializeToElement(new { value = tool.DisplayResult });
        Assert.Same(track, Assert.Single(tool.ToolMusic));
        tool.FunctionName = "another_tool";
        Assert.False(tool.HasToolMusic);
    }

    [Theory]
    [InlineData("media.music_saved", true, false, "track")]
    [InlineData("media.music_failed", true, false, null)]
    [InlineData("media.music_saved", false, false, "track")]
    [InlineData("media.music_saved", true, true, "track")]
    public async Task DesktopMusicNoticesRespectToastPreferencesAndReplay(string type, bool enabled, bool replay, string? mediaId)
    {
        var alerts = new List<AppNotificationTarget?>();
        var desktop = DispatchProxy.Create<IAppNotificationService, Stub>();
        ((Stub)desktop).Handler = (method, args) =>
        {
            if (method.Name == nameof(IAppNotificationService.ShowNotification))
                alerts.Add(args?[2] as AppNotificationTarget);

            return Stub.Empty(method.ReturnType);
        };
        var tokens = DispatchProxy.Create<ITokenStorageService, Stub>();
        ((Stub)tokens).Handler = (_, _) => "fixture";
        var authority = new Authority();
        using var transport = new Handler((request, _) =>
        {
            var content = request.RequestUri!.AbsolutePath switch
            {
                "/notifications/preferences" => JsonSerializer.Serialize(new { categories = new { scheduled_tasks = new { toast = enabled } } }),
                "/notifications/push/config" => """{"windows":{"enabled":false}}""",
                "/notifications" => """{"notifications":[]}""",
                _ => throw new InvalidOperationException(),
            };

            return Task.FromResult(Response(content));
        });
        using var http = new HttpClient(transport);
        var service = new NotificationService(tokens, DispatchProxy.Create<IUserSettingsService, Stub>(), desktop, new Toast(),
            DispatchProxy.Create<IWindowsPushChannelService, Stub>(), new NotificationsClient(http, authority, authority, authority),
            DispatchProxy.Create<ILoggerService, Stub>());
        await service.RefreshAsync();
        Assert.True(service.IsInitialized);

        service.ApplyCreated(new NotificationItem
        {
            Id = "notice",
            Type = type,
            // A library result takes precedence over any conflicting action target.
            Action = new NotificationAction { Type = "open_workflow_run", TargetId = "other-target" },
            SourceType = mediaId == null ? null : "media",
            SourceId = mediaId,
        }, replay, false, null);

        Assert.Single(service.Notifications);
        if (enabled && !replay)
            Assert.Equal(new AppNotificationTarget("library", mediaId), Assert.Single(alerts));
        else
            Assert.Empty(alerts);
    }

    [Theory]
    [InlineData("/library?music=track%2D1", "track-1")]
    [InlineData("/library?video=clip", "clip")]
    [InlineData("/library", null)]
    public void MediaNotificationOpensTheLibrary(string href, string? id)
    {
        var card = new NotificationCardViewModel(new NotificationItem
        {
            Action = new NotificationAction { Type = "open_url", Href = href }
        });
        Assert.True(card.OpensLibrary);
        Assert.Equal(id, card.MediaId);
        Assert.Null(card.TargetConversationId);

        var activated = AppNotificationTarget.Parse(JsonSerializer.Serialize(new { url = href }));
        Assert.Equal(new AppNotificationTarget("library", id), activated);
    }

    [Theory]
    [InlineData("media.music_saved", "/library?music=track", "library")]
    [InlineData("media.video_saved", "/library?video=clip", "library")]
    [InlineData("media.music_failed", "/library", "library")]
    [InlineData("activity.updated", "/library?music=track", "notifications")]
    [InlineData("media.music_saved", "/activity/b2544d40-1066-4dbe-90ed-ba8bd4e0c9e2", "notifications")]
    public void MediaAndActivityPushTargetsStaySeparate(string notificationType, string url, string kind)
    {
        var arguments = JsonSerializer.Serialize(new { notificationType, url, notificationId = "notice" });

        Assert.Equal(kind, AppNotificationTarget.Parse(arguments).Kind);
    }

    [Theory]
    [InlineData("/library?music=")]
    [InlineData("/library?music=track%2Fother")]
    [InlineData("/library?music=track&next=target")]
    [InlineData("https://other.example/library?music=id")]
    public void InvalidMediaLinksCannotOpenPlayback(string url)
    {
        var card = new NotificationCardViewModel(new NotificationItem
        {
            Action = new NotificationAction { Type = "open_url", Href = url },
        });

        Assert.False(card.OpensLibrary);
        Assert.Null(card.MediaId);
        Assert.Equal(AppNotificationTarget.NotificationsFeed, AppNotificationTarget.Parse(JsonSerializer.Serialize(new { url })));
    }
}
